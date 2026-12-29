using NUnit.Framework;
using Rebellion.Game.Units;
using Rebellion.Tactical.Rendering;

namespace Rebellion.Tests.Tactical.Rendering
{
    [TestFixture]
    public sealed class TacticalCombatDetailLevelsTests
    {
        [TestCase(0.9f, true, 0)]
        [TestCase(0.5f, true, 1)]
        [TestCase(0.25f, true, 2)]
        [TestCase(0.03f, true, 3)]
        [TestCase(0.01f, false, 3)]
        [TestCase(1f, false, 1)]
        public void Select_FourAuthoredLevels_UsesProjectedScreenHeight(
            float height,
            bool highDetail,
            int expected
        )
        {
            LevelOfDetail[] levels =
            {
                new(),
                new() { MaxScreenHeight = 0.5f },
                new() { MaxScreenHeight = 0.25f },
                new() { MaxScreenHeight = 0.03f },
            };
            Assert.AreEqual(
                expected,
                TacticalCombatDetailLevels.Select(levels, height, highDetail)
            );
        }

        [Test]
        public void Select_OnlyLevel_RemainsAvailableAtReducedDetail() =>
            Assert.AreEqual(
                0,
                TacticalCombatDetailLevels.Select(new LevelOfDetail[] { new() }, 0, false)
            );
    }
}
