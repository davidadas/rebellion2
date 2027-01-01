using System;
using System.IO;
using NUnit.Framework;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class GameTextTests
    {
        private string _root;

        /// <summary>
        /// Creates an isolated installation for each language test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_root, "Localization"));
        }

        /// <summary>
        /// Releases the temporary tables and installation.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            GameText.Clear();
            Directory.Delete(_root, true);
        }

        [Test]
        public void Load_InterfaceTemplate_ResolvesSharedAndFormattedText()
        {
            File.Copy(
                Path.Combine(
                    UnityEngine.Application.dataPath,
                    "..",
                    "Tools",
                    "Modding",
                    "Localization",
                    "interface.xml"
                ),
                Path.Combine(_root, "Localization", "en.xml")
            );
            GameText.Load(_root, "test", "en");
            Assert.AreEqual("OPTIONS", GameText.Get("OPTIONS", null));
            Assert.AreEqual("Day 10", GameText.Format("Status.Day", $"Tick {10}"));
        }

        [Test]
        public void Load_PartialLanguage_RetainsUntranslatedLabels()
        {
            Install("<String Key=\"Briefing.Title\">Odprawa</String>");
            Assert.That(GameText.Get("Briefing.Title", "Briefing"), Is.EqualTo("Odprawa"));
            Assert.That(GameText.Label("Apply"), Is.EqualTo("Apply"));
        }

        [Test]
        public void Load_PackOverride_ChangesOnlyTheMatchingPack()
        {
            Install(
                "<String Key=\"Name\">Common</String><Pack ID=\"classic\"><String Key=\"Name\">Local</String></Pack>"
            );
            Assert.That(GameText.Label("Name"), Is.EqualTo("Local"));
            GameText.Load(_root, "different", "pl");
            Assert.That(GameText.Label("Name"), Is.EqualTo("Common"));
        }

        [Test]
        public void Load_BrokenFile_DoesNotHideAnotherLanguage()
        {
            File.WriteAllText(Path.Combine(_root, "Localization", "broken.xml"), "<Broken>");
            Install("<String Key=\"Apply\">OK</String>");
            Assert.That(GameText.Label("Apply"), Is.EqualTo("OK"));
        }

        [Test]
        public void Select_UninstalledLanguage_RestoresEnglish()
        {
            Install("<String Key=\"Apply\">OK</String>");
            GameText.Select("fr");
            Assert.That(GameText.Label("Apply"), Is.EqualTo("Apply"));
        }

        [Test]
        public void Format_ReorderedPlaceholders_UsesLocalWordOrder()
        {
            Install("<String Key=\"Order\">{1} / {0}</String>");
            Assert.That(GameText.Format("Order", $"{10} / {20}"), Is.EqualTo("20 / 10"));
        }

        [Test]
        public void Format_MissingPlaceholder_RetainsSourceSentence()
        {
            Install("<String Key=\"Order\">Day</String>");
            Assert.That(GameText.Format("Order", $"Day {10}"), Is.EqualTo("Day 10"));
        }

        [Test]
        public void Format_UnknownPlaceholder_RetainsSourceSentence()
        {
            Install("<String Key=\"Order\">{3}</String>");
            Assert.That(GameText.Format("Order", $"Day {10}"), Is.EqualTo("Day 10"));
        }

        /// <summary>
        /// Loads the supplied entries into a test language.
        /// </summary>
        /// <param name="entries">The XML string elements.</param>
        private void Install(string entries)
        {
            File.WriteAllText(
                Path.Combine(_root, "Localization", "pl.xml"),
                "<Localization Language=\"pl\">" + entries + "</Localization>"
            );
            GameText.Load(_root, "classic", "pl");
        }
    }
}
