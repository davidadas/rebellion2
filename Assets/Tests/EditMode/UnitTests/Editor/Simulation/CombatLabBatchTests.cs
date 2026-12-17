using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Editor.Simulation
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class CombatLabBatchTests
    {
        private ContentPack _pack;
        private string _first;
        private string _second;
        private CapitalShip _firstShip;
        private CapitalShip _secondShip;

        [SetUp]
        public void SetUp()
        {
            _pack = TestContent.Pack;
            _first = _pack.Scenario.PlayableFactionIDs.First();
            _second = _pack.Scenario.PlayableFactionIDs.Skip(1).First();
            _firstShip = _pack.GameData.CapitalShips.First(ship =>
                ship.ManufacturingFactionInstanceIDs.Contains(_first)
            );
            _secondShip = _pack.GameData.CapitalShips.First(ship =>
                ship.ManufacturingFactionInstanceIDs.Contains(_second)
            );
        }

        [TestCase("1.5")]
        [TestCase("true")]
        [TestCase("0")]
        [TestCase("513")]
        public void Execute_RejectsInvalidQuantities(string quantity)
        {
            string request = Request(_firstShip.TypeID, _secondShip.TypeID)
                .Replace("\"count\":1", "\"count\":" + quantity);
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() =>
                Execute(request)
            );
            Assert.IsInstanceOf<ArgumentException>(exception.InnerException);
        }

        [Test]
        public void Execute_RejectsUnknownDesign()
        {
            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() =>
                Execute(Request("not-an-authored-design", _secondShip.TypeID))
            );
            StringAssert.Contains("not in this faction", exception.InnerException.Message);
        }

        [Test]
        public void Catalog_ExportsTheResolvedSmallArtwork()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "CombatLabArtwork-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            try
            {
                BaseGameEntity unit = ArtworkUnit;
                string source = _pack.FileResolver.ResolveFile(
                    unit.SmallDisplayImagePath,
                    ".png",
                    ".jpg",
                    ".jpeg"
                );
                object catalog = Execute("{\"action\":\"catalog\"}", directory);
                object entry = ((IEnumerable)Get(catalog, "factions"))
                    .Cast<object>()
                    .SelectMany(faction => ((IEnumerable)Get(faction, "units")).Cast<object>())
                    .First(candidate => (string)Get(candidate, "id") == unit.TypeID);
                string filename = (string)Get(entry, "thumbnail");
                Assert.AreEqual(Path.GetFileName(filename), filename);
                CollectionAssert.AreEqual(
                    File.ReadAllBytes(source),
                    File.ReadAllBytes(Path.Combine(directory, filename))
                );
            }
            finally
            {
                foreach (string file in Directory.GetFiles(directory))
                    File.Delete(file);
                Directory.Delete(directory);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Thumbnail_UsesDisplayFallbackOrExplicitlyReportsMissingArtwork(bool fallback)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "CombatLabArtwork-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            try
            {
                CapitalShip unit = new()
                {
                    SmallDisplayImagePath = "Pack/CombatLabMissingArtwork",
                    DisplayImagePath = fallback ? ArtworkUnit.SmallDisplayImagePath : null,
                };
                string filename = (string)
                    Runner
                        .GetMethod("ExportThumbnail", BindingFlags.Static | BindingFlags.NonPublic)
                        .Invoke(null, new object[] { _pack, unit, directory });
                if (fallback)
                {
                    string source = _pack.FileResolver.ResolveFile(
                        unit.DisplayImagePath,
                        ".png",
                        ".jpg",
                        ".jpeg"
                    );
                    CollectionAssert.AreEqual(
                        File.ReadAllBytes(source),
                        File.ReadAllBytes(Path.Combine(directory, filename))
                    );
                }
                else
                    Assert.IsNull(filename);
            }
            finally
            {
                foreach (string file in Directory.GetFiles(directory))
                    File.Delete(file);
                Directory.Delete(directory);
            }
        }

        [Test]
        public void Copies_DoNotReuseTheCatalogsMaterializedInstanceIdentity()
        {
            string original = _firstShip.PeekInstanceID();
            try
            {
                string templateID = _firstShip.InstanceID;
                MethodInfo create = Runner.GetMethod(
                    "CreateForce",
                    BindingFlags.Static | BindingFlags.NonPublic
                );
                Type selectionType = create.GetParameters()[2].ParameterType;
                object selection = selectionType
                    .GetMethod("Parse", new[] { typeof(string) })
                    .Invoke(
                        null,
                        new object[] { $"[{{\"typeId\":\"{_firstShip.TypeID}\",\"count\":2}}]" }
                    );
                object force = create.Invoke(null, new[] { _pack, _first, selection });
                var ships = (System.Collections.Generic.List<CapitalShip>)
                    force
                        .GetType()
                        .GetField("Ships", BindingFlags.Instance | BindingFlags.NonPublic)
                        .GetValue(force);
                Assert.AreEqual(2, ships.Select(ship => ship.InstanceID).Distinct().Count());
                Assert.IsTrue(ships.All(ship => ship.InstanceID != templateID));
            }
            finally
            {
                _firstShip.InstanceID = original;
            }
        }

        [Test]
        public void AutoResolve_MatchesProductionResolverAndDoesNotMutateTemplates()
        {
            int firstHull = _firstShip.CurrentHullStrength;
            int secondHull = _secondShip.CurrentHullStrength;
            object output = Execute(Request(_firstShip.TypeID, _secondShip.TypeID));
            object run = ((IEnumerable)Get(output, "runs")).Cast<object>().Single();
            CapitalShip first = (CapitalShip)_firstShip.CreateCopy();
            CapitalShip second = (CapitalShip)_secondShip.CreateCopy();
            first.CurrentHullStrength = first.MaxHullStrength;
            second.CurrentHullStrength = second.MaxHullStrength;
            first.ManufacturingStatus = second.ManufacturingStatus = ManufacturingStatus.Complete;
            var expected = new SpaceCombatAutoResolver(
                _pack.GameData.GameConfig.Combat.SpaceCombat,
                new SystemRandomProvider(42),
                _pack.GameData.Starfighters
            ).Resolve(
                new[] { first },
                Array.Empty<Starfighter>(),
                new[] { second },
                Array.Empty<Starfighter>(),
                false,
                false
            );
            Assert.AreEqual(expected.Winner.ToString(), Get(run, "winner"));
            object attacker = ((IEnumerable)Get(run, "attacker")).Cast<object>().Single();
            object defender = ((IEnumerable)Get(run, "defender")).Cast<object>().Single();
            Assert.AreEqual(
                expected.ShipDamage.FirstOrDefault(d => d.Ship == first)?.HullAfter
                    ?? first.CurrentHullStrength,
                Get(attacker, "remaining")
            );
            Assert.AreEqual(
                expected.ShipDamage.FirstOrDefault(d => d.Ship == second)?.HullAfter
                    ?? second.CurrentHullStrength,
                Get(defender, "remaining")
            );
            Assert.AreEqual(firstHull, _firstShip.CurrentHullStrength);
            Assert.AreEqual(secondHull, _secondShip.CurrentHullStrength);
        }

        [Test]
        public void TacticalTimeLimit_IsExplicitAndIncludesLiveParticipants()
        {
            object output = Execute(
                Request(_firstShip.TypeID, _secondShip.TypeID)
                    .Replace("\"mode\":\"auto\"", "\"mode\":\"tactical\"")
            );
            object run = ((IEnumerable)Get(output, "runs")).Cast<object>().Single();
            Assert.IsFalse((bool)Get(run, "complete"));
            Assert.AreEqual("Time limit", Get(run, "winner"));
            Assert.AreEqual(1, Get(run, "simulatedSeconds"));
            Assert.AreEqual(1, ((IEnumerable)Get(run, "attacker")).Cast<object>().Count());
            Assert.AreEqual(1, ((IEnumerable)Get(run, "defender")).Cast<object>().Count());
        }

        [Test]
        public void FighterOnlySave_ReloadsAtNeutralPlanetWithoutInventingCarriers()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "CombatLabTests-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            try
            {
                Starfighter first = _pack.GameData.Starfighters.First(f =>
                    f.ManufacturingFactionInstanceIDs.Contains(_first)
                );
                Starfighter second = _pack.GameData.Starfighters.First(f =>
                    f.ManufacturingFactionInstanceIDs.Contains(_second)
                );
                object result = Execute(
                    Request(first.TypeID, second.TypeID)
                        .Replace("\"action\":\"run\"", "\"action\":\"save\""),
                    directory
                );
                GameRoot loaded = new SaveGameManager(directory).LoadGameData(
                    Path.GetFileNameWithoutExtension((string)Get(result, "file"))
                );
                Assert.AreEqual(_first, loaded.Summary.PlayerFactionID);
                Assert.AreEqual("PLAYER1", loaded.GetFactionPlayer(_first).PlayerID);
                Assert.AreEqual(
                    PlayerControllerType.Human,
                    loaded.GetFactionPlayer(_first).ControllerType
                );
                ActiveBattle battle = loaded.ActiveBattle;
                Assert.IsNotNull(battle.Resume);
                Assert.IsEmpty(battle.Resume.AttackerFleetIDs);
                Assert.IsEmpty(battle.Resume.DefenderFleetIDs);
                Assert.AreEqual(2, battle.Combatants.Count);
                Assert.IsTrue(battle.Combatants.All(unit => unit.IsFighter));
                Assert.AreEqual(
                    1,
                    battle.Combatants.Count(unit => unit.Side == CombatSide.Attacker)
                );
                Assert.AreEqual(
                    1,
                    battle.Combatants.Count(unit => unit.Side == CombatSide.Defender)
                );
                Planet planet = loaded.GetSceneNodeByInstanceID<Planet>(battle.PlanetInstanceID);
                Assert.IsTrue(string.IsNullOrEmpty(planet.OwnerInstanceID));
            }
            finally
            {
                foreach (string file in Directory.GetFiles(directory))
                    File.Delete(file);
                Directory.Delete(directory);
            }
        }

        private string Request(string attacker, string defender) =>
            "{\"action\":\"run\",\"mode\":\"auto\",\"seed\":42,\"trials\":1,\"maxSeconds\":1,"
            + $"\"attackerFaction\":\"{_first}\",\"defenderFaction\":\"{_second}\","
            + $"\"attacker\":[{{\"typeId\":\"{attacker}\",\"count\":1}}],"
            + $"\"defender\":[{{\"typeId\":\"{defender}\",\"count\":1}}]}}";

        private object Execute(string json, string directory = null)
        {
            MethodInfo execute = Runner.GetMethod(
                "Execute",
                BindingFlags.Static | BindingFlags.NonPublic
            );
            Type jsonType = execute.GetParameters()[0].ParameterType;
            object request = jsonType
                .GetMethod("Parse", new[] { typeof(string) })
                .Invoke(null, new object[] { json });
            return execute.Invoke(null, new[] { request, _pack, directory });
        }

        private static object Get(object value, string name) =>
            value.GetType().GetProperty(name).GetValue(value);

        private static Type Runner =>
            AppDomain
                .CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("CombatLabBatch"))
                .Single(type => type != null);

        private BaseGameEntity ArtworkUnit =>
            _pack
                .GameData.CapitalShips.Cast<BaseGameEntity>()
                .Concat(_pack.GameData.Starfighters)
                .First(unit =>
                    !string.IsNullOrWhiteSpace(unit.SmallDisplayImagePath)
                    && _pack.FileResolver.ResolveFile(
                        unit.SmallDisplayImagePath,
                        ".png",
                        ".jpg",
                        ".jpeg"
                    ) != null
                );
    }
}
