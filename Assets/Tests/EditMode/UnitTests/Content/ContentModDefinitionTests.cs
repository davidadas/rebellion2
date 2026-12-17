using System;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentModDefinitionTests
    {
        [Test]
        public void Data_ClientOnlyManifest_RejectsGameplayStorage()
        {
            ContentModDefinition mod = SerializationHelper.Deserialize<ContentModDefinition>(
                "<ContentModDefinition><ID>visuals</ID><ClientOnly>true</ClientOnly></ContentModDefinition>"
            );

            Assert.Throws<InvalidOperationException>(() => _ = mod.Data);
        }

        [Test]
        public void Data_StoredCampaignValue_LeavesManifestUnchanged()
        {
            ContentModDefinition mod = ContentModDefinition.Create(
                "patrol",
                "1",
                "Patrol",
                new ContentPackDefinition { ID = "pack", Version = "1" }
            );
            string before = SerializationHelper.Serialize(mod);

            mod.Data.Set(new GameRoot(), "origin", "home");

            Assert.That(SerializationHelper.Serialize(mod), Is.EqualTo(before));
        }
    }
}
