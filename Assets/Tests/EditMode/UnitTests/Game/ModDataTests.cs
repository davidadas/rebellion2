using System;
using System.Xml;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Units;
using Rebellion.Modding;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Game
{
    [TestFixture]
    public sealed class ModDataTests
    {
        private ModData _data;

        /// <summary>
        /// Starts each test with an independent gameplay mod.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _data = new ModContext(CreateMod("scouts")).Data;
        }

        [Test]
        public void Set_SameKeyInDifferentMods_KeepsSeparateValues()
        {
            Starfighter fighter = new();
            _data.Set(fighter, "origin", "home");
            new ModContext(CreateMod("patrol")).Data.Set(fighter, "origin", "outpost");

            Assert.That(_data.TryGet(fighter, "origin", out string value), Is.True);
            Assert.That(value, Is.EqualTo("home"));
        }

        [Test]
        public void Set_SeparatorInModID_CannotAliasAnotherModsKey()
        {
            GameRoot game = new();
            new ModContext(CreateMod("scouts/a")).Data.Set(game, "b", "one");

            Assert.That(_data.TryGet(game, "a/b", out _), Is.False);
        }

        [Test]
        public void Set_OwnerWithSameInstanceID_DoesNotShareValues()
        {
            _data.Set(new Officer { InstanceID = "officer" }, "count", "1");

            Assert.That(
                _data.TryGet(new Officer { InstanceID = "officer" }, "count", out _),
                Is.False
            );
        }

        [Test]
        public void Set_InvalidXmlValue_LeavesPreviousValueIntact()
        {
            GameRoot game = new();
            _data.Set(game, "progress", "ready");

            Assert.Throws<XmlException>(() => _data.Set(game, "progress", "\0"));
            Assert.That(_data.TryGet(game, "progress", out string value), Is.True);
            Assert.That(value, Is.EqualTo("ready"));
        }

        [Test]
        public void Set_NullValue_RejectsUnserializableEntry()
        {
            Assert.Throws<ArgumentNullException>(() => _data.Set(new GameRoot(), "count", null));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void Set_MissingKey_RejectsWrite(string key)
        {
            Assert.Throws<ArgumentException>(() => _data.Set(new GameRoot(), key, "value"));
        }

        [Test]
        public void TryGet_LegacySave_LeavesDataAbsent()
        {
            GameRoot game = SerializationHelper.Deserialize<GameRoot>("<Game />");

            Assert.That(_data.TryGet(game, "origin", out string value), Is.False);
            Assert.That(value, Is.Null);
            Assert.That(SerializationHelper.Serialize(game), Does.Not.Contain("<ModData"));
        }

        [Test]
        public void Remove_LastKey_OmitsDataFromSave()
        {
            Starfighter fighter = new();
            _data.Set(fighter, "origin", "home");

            Assert.That(_data.Remove(fighter, "origin"), Is.True);
            Assert.That(_data.Remove(fighter, "origin"), Is.False);
            Assert.That(SerializationHelper.Serialize(fighter), Does.Not.Contain("<ModData"));
        }

        [Test]
        public void Remove_SharedOwner_PreservesOtherModsData()
        {
            GameRoot game = new();
            ModData patrol = new ModContext(CreateMod("patrol")).Data;
            patrol.Set(game, "count", "5");
            _data.Set(game, "count", "1");
            _data.Remove(game, "count");

            Assert.That(patrol.TryGet(game, "count", out string value), Is.True);
            Assert.That(value, Is.EqualTo("5"));
        }

        [Test]
        public void TryGet_RecursiveCopy_RetainsIndependentChildValues()
        {
            Fleet fleet = new();
            CapitalShip ship = new();
            fleet.AddChild(ship);
            _data.Set(ship, "origin", "home");

            ISceneNode copy = fleet.CreateCopy(recursive: true);
            _data.Remove(ship, "origin");

            Assert.That(
                _data.TryGet(copy.GetChildren<CapitalShip>()[0], "origin", out string value),
                Is.True
            );
            Assert.That(value, Is.EqualTo("home"));
        }

        /// <summary>
        /// Creates a gameplay manifest against the same test pack.
        /// </summary>
        /// <param name="id">The stable mod identifier.</param>
        /// <returns>The gameplay manifest.</returns>
        private static ContentModDefinition CreateMod(string id) =>
            ContentModDefinition.Create(
                id,
                "1",
                id,
                new ContentPackDefinition { ID = "pack", Version = "1" }
            );
    }
}
