using System;
using System.IO;
using NUnit.Framework;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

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
        public void Load_MissingLanguageDirectory_ProvidesEnglish()
        {
            Directory.Delete(Path.Combine(_root, "Localization"));
            GameText.Load(_root, "classic", "pl");
            Assert.That(LocalizationSettings.SelectedLocale.Identifier.Code, Is.EqualTo("en"));
            Assert.That(GameText.IsTranslated, Is.False);
        }

        [Test]
        public void Load_XmlLanguage_ResolvesThroughUnityLocalizedString()
        {
            Install("<String Key=\"Apply\">Zastosuj</String>");
            var label = new LocalizedString("Game", "Apply");
            Assert.That(label.GetLocalizedString(), Is.EqualTo("Zastosuj"));
        }

        [Test]
        public void Load_RegionalLanguage_FallsBackThroughParentThenEnglish()
        {
            WriteLanguage(
                "en",
                "<String Key=\"Apply\">Confirm</String><String Key=\"Cancel\">Back</String>"
            );
            WriteLanguage("fr", "<String Key=\"Apply\">Appliquer</String>");
            WriteLanguage("fr-CA", "<String Key=\"Options\">Options du jeu</String>");
            GameText.Load(_root, "classic", "fr-CA");
            Assert.That(GameText.Label("Options"), Is.EqualTo("Options du jeu"));
            Assert.That(GameText.Label("Apply"), Is.EqualTo("Appliquer"));
            Assert.That(GameText.Label("Cancel"), Is.EqualTo("Back"));
            Assert.That(GameText.Label("Other"), Is.EqualTo("Other"));
        }

        [Test]
        public void Label_UnityLocaleChanges_InvalidatesPreviouslyResolvedText()
        {
            WriteLanguage("fr", "<String Key=\"Apply\">Appliquer</String>");
            Install("<String Key=\"Apply\">Zastosuj</String>");
            Assert.That(GameText.Label("Apply"), Is.EqualTo("Zastosuj"));
            LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale(
                "fr"
            );
            Assert.That(GameText.Label("Apply"), Is.EqualTo("Appliquer"));
        }

        [Test]
        public void Clear_InstalledLanguage_RestoresPreviousUnitySettings()
        {
            LocalizationSettings previous = LocalizationSettings.GetInstanceDontCreateDefault();
            Install("<String Key=\"Apply\">Zastosuj</String>");
            GameText.Clear();
            Assert.That(LocalizationSettings.GetInstanceDontCreateDefault(), Is.SameAs(previous));
            Assert.That(GameText.Label("Apply"), Is.EqualTo("Apply"));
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

        [TestCase(1, "Znaleziono 1 grę")]
        [TestCase(2, "Znaleziono 2 gry")]
        [TestCase(5, "Znaleziono 5 gier")]
        [TestCase(12, "Znaleziono 12 gier")]
        [TestCase(22, "Znaleziono 22 gry")]
        public void Plural_PolishSample_UsesLanguageSpecificForms(int count, string expected)
        {
            File.Copy(
                Path.Combine(
                    UnityEngine.Application.dataPath,
                    "..",
                    "Tools",
                    "Modding",
                    "Localization",
                    "pl.xml"
                ),
                Path.Combine(_root, "Localization", "pl.xml")
            );
            GameText.Load(_root, "classic", "pl");
            Assert.That(
                GameText.Plural("Online.FoundGames", count, "Found {0} {0:plural:game|games}"),
                Is.EqualTo(expected)
            );
        }

        [TestCase(0, "Found 0 games")]
        [TestCase(1, "Found 1 game")]
        [TestCase(3, "Found 3 games")]
        public void Plural_PartialTranslation_UsesEnglishRulesForMissingKey(
            int count,
            string expected
        )
        {
            Install("<String Key=\"Apply\">Zastosuj</String>");
            Assert.That(
                GameText.Plural("Online.FoundGames", count, "Found {0} {0:plural:game|games}"),
                Is.EqualTo(expected)
            );
        }

        [TestCase("{0} {0:plural:gra|gry}")]
        [TestCase("{0} {0:plural:gra|gry|gier")]
        public void Plural_MalformedTranslation_RetainsEnglishSentence(string value)
        {
            Install($"<String Key=\"Games\">{value}</String>");
            Assert.That(
                GameText.Plural("Games", 5, "Found {0} {0:plural:game|games}"),
                Is.EqualTo("Found 5 games")
            );
        }

        [Test]
        public void Format_PluralizedDuration_UsesUnitySmartString()
        {
            Install("<String Key=\"Duration\">{0} {0:plural:dzień|dni|dni}</String>");
            Assert.That(GameText.Format("Duration", $"{1} Days"), Is.EqualTo("1 dzień"));
        }

        /// <summary>
        /// Loads the supplied entries into a test language.
        /// </summary>
        /// <param name="entries">The XML string elements.</param>
        private void Install(string entries)
        {
            WriteLanguage("pl", entries);
            GameText.Load(_root, "classic", "pl");
        }

        /// <summary>
        /// Writes a language file into the test installation before its tables are loaded.
        /// </summary>
        /// <param name="language">The file's language code.</param>
        /// <param name="entries">The XML string elements.</param>
        private void WriteLanguage(string language, string entries)
        {
            File.WriteAllText(
                Path.Combine(_root, "Localization", language + ".xml"),
                $"<Localization Language=\"{language}\">{entries}</Localization>"
            );
        }
    }
}
