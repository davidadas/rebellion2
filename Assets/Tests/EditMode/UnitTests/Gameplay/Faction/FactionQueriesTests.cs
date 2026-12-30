using System;
using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class FactionQueriesTests
    {
        [Test]
        public void GetFactions_RosterChanges_ReflectsMembershipWithoutAllowingListEdits()
        {
            GameRoot game = new();
            FactionQueries queries = new(game);
            IReadOnlyList<Faction> factions = queries.GetFactions();
            Faction added = new() { InstanceID = "added" };
            game.GetFactions().Add(added);

            Assert.AreSame(added, factions[0]);
            Assert.Throws<NotSupportedException>(() => ((IList<Faction>)factions).Clear());
            Assert.AreEqual(1, game.GetFactions().Count);
        }

        [Test]
        public void GetPlayerFaction_LocalPlayerChanges_ReturnsCurrentLiveFaction()
        {
            GameRoot game = new();
            Faction first = new() { InstanceID = "first" };
            Faction second = new() { InstanceID = "second" };
            game.GetFactions().AddRange(new[] { first, second });
            FactionQueries queries = new(game);

            game.LocalPlayerFactionID = first.InstanceID;
            Assert.AreSame(first, queries.GetPlayerFaction());
            game.LocalPlayerFactionID = second.InstanceID;
            Assert.AreSame(second, queries.GetPlayerFaction());
        }

        [Test]
        public void TryGetFaction_SameIdAcrossCampaigns_ReturnsOnlyTheBoundFaction()
        {
            GameRoot game = new();
            Faction faction = new() { InstanceID = "one" };
            game.GetFactions().Add(faction);
            GameRoot other = new();
            other.GetFactions().Add(new Faction { InstanceID = "one" });

            Assert.IsTrue(new FactionQueries(game).TryGetFaction("one", out Faction found));
            Assert.AreSame(faction, found);
            Assert.IsTrue(new FactionQueries(other).TryGetFaction("one", out Faction second));
            Assert.AreSame(other.GetFactions()[0], second);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("unknown")]
        [TestCase("ONE")]
        public void TryGetFaction_UnmatchedId_ClearsOutput(string id)
        {
            GameRoot game = new();
            game.GetFactions().Add(new Faction { InstanceID = "one" });
            Assert.IsFalse(new FactionQueries(game).TryGetFaction(id, out Faction found));
            Assert.IsNull(found);
        }
    }
}
