using System;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Modding;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentModDefinitionTests
    {
        [Test]
        public void ModContext_ClientOnlyManifest_RejectsGameplayStorage()
        {
            ContentModDefinition mod = SerializationHelper.Deserialize<ContentModDefinition>(
                "<ContentModDefinition><ID>visuals</ID><ClientOnly>true</ClientOnly></ContentModDefinition>"
            );

            Assert.Throws<InvalidOperationException>(() => new ModContext(mod));
        }

        [Test]
        public void ModContext_StoredCampaignValue_LeavesManifestUnchanged()
        {
            ContentModDefinition mod = ContentModDefinition.Create(
                "patrol",
                "1",
                "Patrol",
                new ContentPackDefinition { ID = "pack", Version = "1" }
            );
            string before = SerializationHelper.Serialize(mod);

            new ModContext(mod).Data.Set(new GameRoot(), "origin", "home");

            Assert.That(SerializationHelper.Serialize(mod), Is.EqualTo(before));
        }
    }
}
