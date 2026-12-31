using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Rebellion.Game.Factions;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Game.Factions
{
    [TestFixture]
    public class FactionSettingsTests
    {
        [Test]
        public void CreateCopy_HeadquartersLossPenalty_PreservesValueThroughSerialization()
        {
            FactionSettings settings = new();
            settings.Headquarters.LossPenalty = 7;
            FactionSettings copy = settings.CreateCopy();
            settings.Headquarters.LossPenalty = 0;

            GameSerializer serializer = new(typeof(FactionSettings));
            using StringWriter output = new();
            serializer.Serialize(output, copy);
            using StringReader input = new(output.ToString());
            FactionSettings restored = (FactionSettings)serializer.Deserialize(input);

            Assert.AreEqual(7, restored.Headquarters.LossPenalty);
        }

        [Test]
        public void CreateCopy_VictoryRules_CopiesValuesWithoutSharingOfficerList()
        {
            FactionSettings settings = new FactionSettings
            {
                ConquestOfficerInstanceIDs = new List<string> { "leader" },
            };

            FactionSettings copy = settings.CreateCopy();
            copy.ConquestOfficerInstanceIDs.Add("second-leader");

            CollectionAssert.AreEqual(new[] { "leader" }, settings.ConquestOfficerInstanceIDs);
            CollectionAssert.AreEqual(
                new[] { "leader", "second-leader" },
                copy.ConquestOfficerInstanceIDs
            );
        }
    }
}
