using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class MissionDetectionTests
    {
        [Test]
        public void BeginEvaluation_NestedEstimate_RestoresOuterCommander()
        {
            GameRoot game = new GameRoot();
            game.SetConfig(new GameConfig());
            Planet planet = new Planet { InstanceID = "planet" };
            Regiment detector = new Regiment { InstanceID = "regiment" };
            Officer original = new Officer { InstanceID = "original" };
            Officer replacement = new Officer { InstanceID = "replacement" };
            Officer commander = original;
            MissionDetection detection = new MissionDetection(game, (_, _) => commander, false);

            using (detection.BeginEvaluation())
            {
                Assert.AreSame(
                    original,
                    detection.GetEncounterDefender(detector, planet).Commander
                );
                commander = replacement;
                using (detection.BeginEvaluation())
                    Assert.AreSame(
                        replacement,
                        detection.GetEncounterDefender(detector, planet).Commander
                    );

                Assert.AreSame(
                    original,
                    detection.GetEncounterDefender(detector, planet).Commander
                );
            }
        }

        [TestCase(true, 1)]
        [TestCase(false, 2)]
        public void BeginEvaluation_SequentialEstimates_OnlyReusesObservedCommanders(
            bool reuseObservedState,
            int expectedLookups
        )
        {
            GameRoot game = new GameRoot();
            game.SetConfig(new GameConfig());
            Planet planet = new Planet { InstanceID = "planet" };
            Regiment detector = new Regiment { InstanceID = "regiment" };
            int lookups = 0;
            MissionDetection detection = new MissionDetection(
                game,
                (_, _) =>
                {
                    lookups++;
                    return null;
                },
                reuseObservedState
            );

            using (detection.BeginEvaluation())
                detection.GetEncounterDefender(detector, planet);
            using (detection.BeginEvaluation())
                detection.GetEncounterDefender(detector, planet);

            Assert.AreEqual(expectedLookups, lookups);
        }
    }
}
