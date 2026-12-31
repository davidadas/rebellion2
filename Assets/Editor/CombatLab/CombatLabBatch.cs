using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Rebellion.AI.Tactical;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Generation;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;
using UnityEditor;

/// <summary>
/// Executes isolated balance experiments using the production content and combat boundaries.
/// </summary>
public static class CombatLabBatch
{
    internal const int MaximumUnitsPerSide = 512;

    /// <summary>
    /// Processes one JSON request supplied by the local combat-lab host.
    /// </summary>
    public static void Run()
    {
        string output = Argument("-combatLabOutput");
        try
        {
            JObject request = JObject.Parse(File.ReadAllText(Argument("-combatLabRequest")));
            string requestedPack = request.Value<string>("pack");
            ContentPack pack = ContentPackLoader.OpenActive(
                Argument("-contentPath"),
                requestedPack,
                null,
                reportRecovery: message => throw new InvalidDataException(message)
            );
            if (!string.IsNullOrEmpty(requestedPack) && pack.Definition.ID != requestedPack)
                throw new InvalidDataException("The requested pack could not be loaded.");
            object result = Execute(request, pack, Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonConvert.SerializeObject(result, Formatting.Indented));
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            GameLogger.LogException(exception);
            File.WriteAllText(
                output,
                JsonConvert.SerializeObject(new { error = exception.Message })
            );
            EditorApplication.Exit(1);
        }
    }

    private static string Argument(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        if (index < 0 || index + 1 == args.Length)
            throw new ArgumentException($"Missing argument {name}.");
        return args[index + 1];
    }

    internal static object Execute(JObject request, ContentPack pack, string directory)
    {
        if (request.Value<string>("action") == "catalog")
            return Catalog(pack, directory);
        try
        {
            return ExecuteExperiment(request, pack, directory);
        }
        finally
        {
            BaseGameEntity.SetInstanceIdSeed(null);
        }
    }

    private static object ExecuteExperiment(JObject request, ContentPack pack, string directory)
    {
        string action = request.Value<string>("action");
        if (action != "run" && action != "save")
            throw new ArgumentException("Unknown combat-lab action.");
        string attackerID = request.Value<string>("attackerFaction");
        string defenderID = request.Value<string>("defenderFaction");
        if (attackerID == defenderID)
            throw new ArgumentException("Choose two different factions.");
        int seed = Integer(request, "seed", 0, int.MaxValue);
        BaseGameEntity.SetInstanceIdSeed(seed);
        Force attacker = CreateForce(pack, attackerID, request["attacker"] as JArray);
        Force defender = CreateForce(pack, defenderID, request["defender"] as JArray);
        if (action == "save")
            return GenerateSave(pack, attacker, defender, seed, directory);
        int trials = Integer(request, "trials", 1, 100);
        int seconds = Integer(request, "maxSeconds", 1, 3600);
        string mode = request.Value<string>("mode");
        if (mode != "auto" && mode != "tactical")
            throw new ArgumentException("Mode must be auto or tactical.");
        List<object> runs = new();
        for (int index = 0; index < trials; index++)
        {
            int runSeed = unchecked((seed + index) & int.MaxValue);
            BaseGameEntity.SetInstanceIdSeed(runSeed);
            Force first = CreateForce(pack, attackerID, (JArray)request["attacker"]);
            Force second = CreateForce(pack, defenderID, (JArray)request["defender"]);
            Stopwatch watch = Stopwatch.StartNew();
            SpaceCombatResult result;
            IReadOnlyList<CombatUnit> units = null;
            bool complete = true;
            int elapsed = 0;
            if (mode == "auto")
                result = new SpaceCombatAutoResolver(
                    pack.GameData.GameConfig.Combat.SpaceCombat,
                    new SystemRandomProvider(runSeed),
                    pack.GameData.Starfighters
                ).Resolve(
                    first.Ships,
                    first.Fighters,
                    second.Ships,
                    second.Fighters,
                    false,
                    false,
                    airborneFighters: first.Fighters.Concat(second.Fighters).ToHashSet()
                );
            else
            {
                (
                    GameRoot Game,
                    Planet Planet,
                    SpaceCombatDecision Decision,
                    ActiveBattle Battle,
                    TacticalCombatSession Session
                ) encounter = CreateEncounter(pack, first, second, runSeed);
                encounter.Session.AttackRunMovieRequested += movie => movie.Complete();
                encounter.Session.SetAutomated(CombatSide.Attacker, true);
                encounter.Session.SetAutomated(CombatSide.Defender, true);
                while (!encounter.Session.IsComplete && elapsed < seconds * 1000)
                {
                    encounter.Session.Advance(50);
                    elapsed += 50;
                }
                complete = encounter.Session.IsComplete;
                result = complete ? encounter.Session.CaptureResult() : null;
                units = encounter.Session.Units;
            }
            runs.Add(
                new
                {
                    seed = runSeed,
                    complete,
                    winner = complete ? result.Winner.ToString() : "Time limit",
                    attackerOutcome = result?.AttackerOutcome.ToString(),
                    defenderOutcome = result?.DefenderOutcome.ToString(),
                    iterations = result?.IterationsCompleted,
                    simulatedSeconds = mode == "tactical" ? (double?)elapsed / 1000 : null,
                    milliseconds = watch.ElapsedMilliseconds,
                    attacker = Summarize(first, result, units),
                    defender = Summarize(second, result, units),
                }
            );
        }
        return new
        {
            mode,
            content = new
            {
                pack = pack.Definition.ID,
                version = pack.Definition.Version,
                scenario = pack.Scenario.ID,
                mods = pack
                    .FileResolver.GameplayMods.Select(mod => new
                    {
                        id = mod.ID,
                        version = mod.Version,
                    })
                    .ToArray(),
            },
            setup = request,
            runs,
        };
    }

    private static object Catalog(ContentPack pack, string directory) =>
        new
        {
            pack = pack.Definition.ID,
            version = pack.Definition.Version,
            name = pack.Definition.DisplayName,
            maximumUnitsPerSide = MaximumUnitsPerSide,
            factions = pack
                .GameData.Factions.Where(f =>
                    pack.Scenario.PlayableFactionIDs.Contains(f.InstanceID)
                )
                .Select(f => new
                {
                    id = f.InstanceID,
                    name = f.DisplayName,
                    units = pack
                        .GameData.CapitalShips.Where(s =>
                            s.ManufacturingFactionInstanceIDs?.Contains(f.InstanceID) == true
                        )
                        .Select(s => new
                        {
                            id = s.TypeID,
                            name = s.DisplayName,
                            kind = "Capital ship",
                            cost = s.ConstructionCost,
                            maintenance = s.MaintenanceCost,
                            thumbnail = ExportThumbnail(pack, s, directory),
                        })
                        .Concat(
                            pack.GameData.Starfighters.Where(s =>
                                    s.ManufacturingFactionInstanceIDs?.Contains(f.InstanceID)
                                    == true
                                )
                                .Select(s => new
                                {
                                    id = s.TypeID,
                                    name = s.DisplayName,
                                    kind = "Squadron",
                                    cost = s.ConstructionCost,
                                    maintenance = s.MaintenanceCost,
                                    thumbnail = ExportThumbnail(pack, s, directory),
                                })
                        )
                        .OrderBy(u => u.kind)
                        .ThenBy(u => u.name)
                        .ToArray(),
                })
                .ToArray(),
        };

    internal static string ExportThumbnail(ContentPack pack, BaseGameEntity unit, string directory)
    {
        foreach (string address in new[] { unit.SmallDisplayImagePath, unit.DisplayImagePath })
        {
            if (string.IsNullOrWhiteSpace(address))
                continue;
            string source = pack.FileResolver.ResolveFile(address, ".png", ".jpg", ".jpeg");
            if (source == null)
                continue;
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                continue;
            string filename = Guid.NewGuid().ToString("N") + extension;
            File.Copy(source, Path.Combine(directory, filename));
            return filename;
        }
        return null;
    }

    internal static int Integer(JObject request, string field, int minimum, int maximum)
    {
        JToken value = request[field];
        if (value?.Type != JTokenType.Integer)
            throw new ArgumentException($"{field} must be an integer.");
        long number = value.Value<long>();
        if (number < minimum || number > maximum)
            throw new ArgumentException($"{field} must be between {minimum} and {maximum}.");
        return (int)number;
    }

    internal sealed class Force
    {
        internal string FactionID;
        internal List<CapitalShip> Ships = new();
        internal List<Starfighter> Fighters = new();
    }

    internal static Force CreateForce(ContentPack pack, string factionID, JArray selection)
    {
        if (!pack.Scenario.PlayableFactionIDs.Contains(factionID))
            throw new ArgumentException("Unknown playable faction.");
        if (selection == null || selection.Count > MaximumUnitsPerSide)
            throw new ArgumentException("A bounded unit selection is required.");
        Force force = new() { FactionID = factionID };
        HashSet<string> seen = new(StringComparer.Ordinal);
        int total = 0;
        foreach (JToken item in selection)
        {
            if (item is not JObject entry)
                throw new ArgumentException("Each selection must be an object.");
            string id = entry.Value<string>("typeId");
            if (id == null || !seen.Add(id))
                throw new ArgumentException("Unit IDs must be present and unique.");
            int count = Integer(entry, "count", 1, MaximumUnitsPerSide);
            total += count;
            if (total > MaximumUnitsPerSide)
                throw new ArgumentException(
                    $"Each side is limited to {MaximumUnitsPerSide} units."
                );
            CapitalShip ship = pack.GameData.CapitalShips.FirstOrDefault(s =>
                s.TypeID == id && s.ManufacturingFactionInstanceIDs?.Contains(factionID) == true
            );
            Starfighter fighter = pack.GameData.Starfighters.FirstOrDefault(s =>
                s.TypeID == id && s.ManufacturingFactionInstanceIDs?.Contains(factionID) == true
            );
            if (ship == null && fighter == null)
                throw new ArgumentException($"Unit '{id}' is not in this faction's roster.");
            for (int index = 0; index < count; index++)
            {
                if (ship != null)
                {
                    CapitalShip copy = (CapitalShip)ship.CreateCopy();
                    copy.InstanceID = null;
                    copy.OwnerInstanceID = factionID;
                    copy.CurrentHullStrength = copy.MaxHullStrength;
                    copy.ManufacturingStatus = ManufacturingStatus.Complete;
                    force.Ships.Add(copy);
                }
                else
                {
                    Starfighter copy = (Starfighter)fighter.CreateCopy();
                    copy.InstanceID = null;
                    copy.OwnerInstanceID = factionID;
                    copy.CurrentSquadronSize = copy.MaxSquadronSize;
                    copy.ManufacturingStatus = ManufacturingStatus.Complete;
                    force.Fighters.Add(copy);
                }
            }
        }
        if (total == 0)
            throw new ArgumentException("Select at least one unit on each side.");
        return force;
    }

    private static object Summarize(
        Force force,
        SpaceCombatResult result,
        IReadOnlyList<CombatUnit> units
    )
    {
        return force
            .Ships.Select(ship => new
            {
                id = ship.TypeID,
                name = ship.DisplayName,
                kind = "Capital ship",
                remaining = (double?)
                    result
                        ?.ShipDamage.FirstOrDefault(d => d.Ship.InstanceID == ship.InstanceID)
                        ?.HullAfter
                    ?? units?.First(u => u.InstanceID == ship.InstanceID).Hull
                    ?? ship.CurrentHullStrength,
            })
            .Concat(
                force.Fighters.Select(fighter => new
                {
                    id = fighter.TypeID,
                    name = fighter.DisplayName,
                    kind = "Squadron",
                    remaining = (double?)
                        result
                            ?.FighterLosses.FirstOrDefault(d =>
                                d.Fighter.InstanceID == fighter.InstanceID
                            )
                            ?.SquadsAfter
                        ?? units?.First(u => u.InstanceID == fighter.InstanceID).SquadronSize
                        ?? fighter.CurrentSquadronSize,
                })
            )
            .GroupBy(unit => new
            {
                unit.id,
                unit.name,
                unit.kind,
            })
            .Select(group => new
            {
                group.Key.id,
                group.Key.name,
                group.Key.kind,
                initial = group.Count(),
                surviving = group.Count(unit => unit.remaining > 0),
                remaining = group.Sum(unit => unit.remaining),
            })
            .ToArray();
    }

    private static (
        GameRoot Game,
        Planet Planet,
        SpaceCombatDecision Decision,
        ActiveBattle Battle,
        TacticalCombatSession Session
    ) CreateEncounter(ContentPack pack, Force attacker, Force defender, int seed)
    {
        GameSummary summary = pack.CreateDefaultGameSummary();
        summary.Seed = seed;
        summary.PlayerFactionID = attacker.FactionID;
        GameRoot game = new GameBuilder(summary, pack.GameData).BuildGame();
        foreach (Faction faction in game.GetFactions())
            game.SetFactionController(
                faction.InstanceID,
                faction.InstanceID == attacker.FactionID
                    ? "PLAYER1"
                    : game.GetFactionPlayer(faction.InstanceID).PlayerID,
                faction.InstanceID == attacker.FactionID
                    ? PlayerControllerType.Human
                    : PlayerControllerType.AI
            );
        Planet planet =
            game.GetSceneNodesByType<Planet>()
                .FirstOrDefault(p => string.IsNullOrEmpty(p.OwnerInstanceID))
            ?? throw new InvalidOperationException("The generated campaign has no neutral planet.");
        foreach (ISceneNode child in planet.GetChildren<ISceneNode>().ToArray())
            if (child is Fleet or Starfighter)
                game.DeleteNode(child);
        Fleet firstFleet = Attach(attacker, "Combat Lab attackers");
        Fleet secondFleet = Attach(defender, "Combat Lab defenders");
        SpaceCombatDecision decision = new()
        {
            PlanetInstanceID = planet.InstanceID,
            AttackerOwnerInstanceID = attacker.FactionID,
            DefenderOwnerInstanceID = defender.FactionID,
            AttackerFleetInstanceIDs = firstFleet == null ? new() : new() { firstFleet.InstanceID },
            DefenderFleetInstanceIDs =
                secondFleet == null ? new() : new() { secondFleet.InstanceID },
        };
        SpaceCombatQueries queries = new(game, new MovementQueries(game));
        TacticalCombatSession session = null;
        TacticalCombatFactory factory = new(
            game,
            (faction, random, paused) =>
                new TacticalCombatAudio(
                    pack.GameData.FactionThemes.GetCombatSounds(faction),
                    pack.GameData.FactionThemes.GetCombatVoices(faction),
                    random,
                    paused,
                    // Fast-forward notification timing with the battle, not wall-clock time.
                    () => unchecked((uint)(session?.SystemTime ?? 0))
                ),
            queries,
            TacticalCombatPlanner.Attach,
            () => new LinearCongruentialRandomProvider((uint)seed),
            localClock: () => DateTimeOffset.FromUnixTimeSeconds(seed),
            starfighterTypes: pack.GameData.Starfighters
        );
        if (!factory.TryPrepare(decision, out TacticalCombatFactory.EncounterRoster roster))
            throw new InvalidOperationException("The selected forces could not be deployed.");
        (ActiveBattle Battle, TacticalCombatSession Session) encounter = factory.Create(roster);
        session = encounter.Session;
        return (game, planet, decision, encounter.Battle, encounter.Session);

        Fleet Attach(Force force, string name)
        {
            Fleet fleet = null;
            if (force.Ships.Count > 0)
            {
                fleet = new Fleet(force.FactionID, name);
                game.AttachNode(fleet, planet);
                foreach (CapitalShip ship in force.Ships)
                    game.AttachNode(ship, fleet);
            }
            // Both sides' squadrons start airborne, independent of carrier capacity.
            foreach (Starfighter fighter in force.Fighters)
                game.AttachNode(fighter, planet);
            return fleet;
        }
    }

    private static object GenerateSave(
        ContentPack pack,
        Force attacker,
        Force defender,
        int seed,
        string directory
    )
    {
        (
            GameRoot Game,
            Planet Planet,
            SpaceCombatDecision Decision,
            ActiveBattle Battle,
            TacticalCombatSession Session
        ) encounter = CreateEncounter(pack, attacker, defender, seed);
        encounter.Session.IsPaused = true;
        encounter.Session.CaptureForSave();
        encounter.Battle.Resume.AttackerFleetIDs.AddRange(
            encounter.Decision.AttackerFleetInstanceIDs
        );
        encounter.Battle.Resume.DefenderFleetIDs.AddRange(
            encounter.Decision.DefenderFleetInstanceIDs
        );
        encounter.Game.ActiveBattle = encounter.Battle;
        string filename = "combat-lab-" + Guid.NewGuid().ToString("N");
        SaveGameManager saves = new(directory);
        saves.SaveGameData(
            encounter.Game,
            filename,
            "Combat Lab - " + encounter.Planet.DisplayName
        );
        GameRoot loaded = saves.LoadGameData(filename);
        new GameContentBinding(pack).Prepare(loaded);
        using GameSession restored = new(loaded, pack.GameData);
        restored.Tick.ReconcileLoadedState();
        TacticalCombatSession resumed =
            restored.GetService<SpaceCombatCommands>().ActiveTacticalCombat
            ?? throw new InvalidDataException("The saved encounter could not be restored.");
        HashSet<string> expected = attacker
            .Ships.Cast<BaseSceneNode>()
            .Concat(attacker.Fighters)
            .Concat(defender.Ships)
            .Concat(defender.Fighters)
            .Select(unit => unit.InstanceID)
            .ToHashSet(StringComparer.Ordinal);
        if (
            !expected.SetEquals(resumed.Units.Select(unit => unit.InstanceID))
            || resumed.Units.Count != expected.Count
        )
            throw new InvalidDataException("The saved encounter lost participants.");
        return new
        {
            file = filename + ".sav",
            planet = encounter.Planet.DisplayName,
            participants = resumed.Units.Count,
            message = "Loads into a paused tactical encounter at a neutral planet. Enable 3D combat before loading.",
        };
    }
}
