using System;
using System.Linq;
using NUnit.Framework;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentModLoadOrderTests
    {
        [Test]
        public void OrderAvailable_EmptyInventory_ReturnsNoMods()
        {
            Assert.That(
                ContentModLoadOrder.OrderAvailable(Array.Empty<ContentModDefinition>(), null),
                Is.Empty
            );
        }

        [Test]
        public void OrderAvailable_SingleMod_ReturnsThatMod()
        {
            ContentModDefinition mod = CreateMod("alone");

            Assert.That(
                ContentModLoadOrder.OrderAvailable(new[] { mod }, new[] { "unavailable" }),
                Is.EqualTo(new[] { mod })
            );
        }

        [Test]
        public void OrderAvailable_ClientsPreferredBeforeShared_KeepsSharedModsFirst()
        {
            ContentModDefinition[] mods =
            {
                CreateMod("client", "<ClientOnly>true</ClientOnly>"),
                CreateMod("shared-after", "<LoadAfter><ModID>shared-before</ModID></LoadAfter>"),
                CreateMod("shared-before"),
            };

            var ordered = ContentModLoadOrder.OrderAvailable(
                mods,
                mods.Select(mod => mod.ID).ToArray()
            );

            Assert.That(
                ordered.Select(mod => mod.ID),
                Is.EqualTo(new[] { "shared-before", "shared-after", "client" })
            );
        }

        [Test]
        public void OrderAvailable_InventoryContainsACycle_OnlyReturnsResolvableMods()
        {
            ContentModDefinition[] mods =
            {
                CreateMod("first", "<LoadAfter><ModID>second</ModID></LoadAfter>"),
                CreateMod("second", "<LoadAfter><ModID>first</ModID></LoadAfter>"),
                CreateMod("dependent", "<LoadAfter><ModID>second</ModID></LoadAfter>"),
                CreateMod("independent"),
            };

            var ordered = ContentModLoadOrder.OrderAvailable(mods, null);

            Assert.That(ordered.Select(mod => mod.ID), Is.EqualTo(new[] { "independent" }));
        }

        /// <summary>
        /// Creates a manifest with the supplied author rules.
        /// </summary>
        /// <param name="id">The mod identifier.</param>
        /// <param name="rules">The XML declaring the rules.</param>
        /// <returns>The mod definition.</returns>
        private static ContentModDefinition CreateMod(string id, string rules = "") =>
            SerializationHelper.Deserialize<ContentModDefinition>(
                $"<ContentModDefinition><ID>{id}</ID><Version>1.0.0</Version>{rules}</ContentModDefinition>"
            );
    }
}
