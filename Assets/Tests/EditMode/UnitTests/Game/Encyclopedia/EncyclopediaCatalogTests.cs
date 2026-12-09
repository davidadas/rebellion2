using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game.Encyclopedia;

namespace Rebellion.Tests.Game.Encyclopedia
{
    [TestFixture]
    public class EncyclopediaCatalogTests
    {
        [Test]
        public void GetRows_WithNullCategory_ReturnsVisibleEntriesSortedByName()
        {
            EncyclopediaCatalog catalog = new EncyclopediaCatalog(
                new[]
                {
                    new EncyclopediaEntry
                    {
                        TypeID = "SHIP1",
                        DisplayName = "Nebulon-B Frigate",
                        Category = EncyclopediaEntryCategory.Ship,
                    },
                    new EncyclopediaEntry
                    {
                        TypeID = "SECTOR1",
                        DisplayName = "Balmorra",
                        Category = EncyclopediaEntryCategory.System,
                    },
                }
            );

            List<EncyclopediaEntry> rows = catalog.GetRows(null, null);

            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual("Balmorra", rows[0].DisplayName);
            Assert.AreEqual("Nebulon-B Frigate", rows[1].DisplayName);
        }

        [Test]
        public void GetRows_WithCategory_ReturnsMatchingCategoryRows()
        {
            EncyclopediaCatalog catalog = new EncyclopediaCatalog(
                new[]
                {
                    new EncyclopediaEntry
                    {
                        TypeID = "SHIP1",
                        DisplayName = "Nebulon-B Frigate",
                        Category = EncyclopediaEntryCategory.Ship,
                    },
                    new EncyclopediaEntry
                    {
                        TypeID = "SECTOR1",
                        DisplayName = "Balmorra",
                        Category = EncyclopediaEntryCategory.System,
                    },
                }
            );

            List<EncyclopediaEntry> rows = catalog.GetRows(EncyclopediaEntryCategory.Ship, null);

            Assert.AreEqual(1, rows.Count);
            Assert.AreEqual("SHIP1", rows[0].TypeID);
        }

        [Test]
        public void GetRows_WithFactionVisibility_ExcludesOtherFactionEntries()
        {
            EncyclopediaCatalog catalog = new EncyclopediaCatalog(
                new[]
                {
                    new EncyclopediaEntry
                    {
                        TypeID = "VISIBLE",
                        DisplayName = "Visible",
                        Category = EncyclopediaEntryCategory.Ship,
                        VisibleFactionInstanceID = "FNALL1",
                    },
                    new EncyclopediaEntry
                    {
                        TypeID = "HIDDEN",
                        DisplayName = "Hidden",
                        Category = EncyclopediaEntryCategory.Ship,
                        VisibleFactionInstanceID = "FNEMP1",
                    },
                }
            );

            List<EncyclopediaEntry> rows = catalog.GetRows(
                EncyclopediaEntryCategory.Ship,
                "FNALL1"
            );

            Assert.AreEqual(1, rows.Count);
            Assert.AreEqual("VISIBLE", rows[0].TypeID);
        }

        [TestCase("FNALL1", "Alliance description")]
        [TestCase(null, "Neutral description")]
        public void GetRows_NeutralAndFactionMissionDescriptions_ShowsOneForTheViewer(
            string viewer,
            string expected
        )
        {
            EncyclopediaCatalog catalog = CreateMissionCatalog();

            List<EncyclopediaEntry> entries = catalog.GetRows(
                EncyclopediaEntryCategory.Mission,
                viewer
            );

            Assert.That(entries.Count, Is.EqualTo(1));
            Assert.That(entries[0].Description, Is.EqualTo(expected));
        }

        [TestCase("FNALL1", "Alliance description")]
        [TestCase(null, "Neutral description")]
        public void FindEntry_NeutralAndFactionMissionDescriptions_ResolvesTheViewer(
            string viewer,
            string expected
        )
        {
            EncyclopediaCatalog catalog = CreateMissionCatalog();

            Assert.That(catalog.FindEntry("Espionage", viewer).Description, Is.EqualTo(expected));
        }

        [Test]
        public void GetRows_FactionArticleWithOnlyDescription_LeavesArtworkUnset()
        {
            EncyclopediaCatalog catalog = CreateMissionCatalog();

            EncyclopediaEntry entry = catalog.GetRows(EncyclopediaEntryCategory.Mission, "FNALL1")[
                0
            ];

            Assert.That(entry.ImagePath, Is.Null);
        }

        [Test]
        public void FindEntry_FactionArticleWithOnlyDescription_LeavesArtworkUnset()
        {
            EncyclopediaCatalog catalog = CreateMissionCatalog();

            EncyclopediaEntry entry = catalog.FindEntry("Espionage", "FNALL1");

            Assert.That(entry.ImagePath, Is.Null);
        }

        [Test]
        public void GetRows_FactionWithoutAnArticle_OmitsTheNeutralMission()
        {
            EncyclopediaCatalog catalog = CreateMissionCatalog();

            Assert.That(catalog.GetRows(EncyclopediaEntryCategory.Mission, "FNEMP1"), Is.Empty);
        }

        [Test]
        public void FindEntry_FactionWithoutAnArticle_ReturnsNull()
        {
            EncyclopediaCatalog catalog = CreateMissionCatalog();

            Assert.That(catalog.FindEntry("Espionage", "FNEMP1"), Is.Null);
        }

        /// <summary>
        /// Creates a mission with a shared description and an Alliance-specific entry.
        /// </summary>
        /// <returns>The catalog in the order shared and faction definitions are loaded.</returns>
        private static EncyclopediaCatalog CreateMissionCatalog() =>
            new EncyclopediaCatalog(
                new[]
                {
                    new EncyclopediaEntry
                    {
                        TypeID = "Espionage",
                        Category = EncyclopediaEntryCategory.Mission,
                        Description = "Neutral description",
                        ImagePath = "Pack/shared-espionage",
                    },
                    new EncyclopediaEntry
                    {
                        TypeID = "Espionage",
                        Category = EncyclopediaEntryCategory.Mission,
                        VisibleFactionInstanceID = "FNALL1",
                        Description = "Alliance description",
                    },
                }
            );
    }
}
