using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    /// <summary>
    /// Owns the isolated content installation shared by authoring integration fixtures.
    /// </summary>
    public abstract class ContentPackEditorTestBase
    {
        protected string contentRoot;

        /// <summary>
        /// Creates an isolated content root for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            contentRoot = Path.Combine(
                ContentEditorPaths.Resolve(Path.GetTempPath()),
                "content-pack-editor-" + Guid.NewGuid().ToString("N"),
                "Content"
            );
            Directory.CreateDirectory(Path.Combine(contentRoot, "Packs", "BasePack", "Data"));
            WriteBasePack();
        }

        /// <summary>
        /// Removes the isolated content root after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(contentRoot))
                Directory.Delete(Directory.GetParent(contentRoot).FullName, true);
        }

        /// <summary>
        /// Captures an expected failure through the asynchronous authoring API.
        /// </summary>
        /// <param name="operation">The operation expected to fail.</param>
        /// <typeparam name="TException">The expected failure type.</typeparam>
        /// <returns>The captured failure.</returns>
        protected static async Task<TException> ExpectFailureAsync<TException>(Func<Task> operation)
            where TException : Exception
        {
            try
            {
                await operation();
            }
            catch (TException exception)
            {
                return exception;
            }
            Assert.Fail("The invalid authoring operation must fail.");
            return null;
        }

        /// <summary>
        /// Creates a derived pack without changing its inheritance source.
        /// </summary>
        /// <returns>The working project.</returns>
        protected ContentPackEditorProject CreateLoadableProject()
        {
            return ContentEditorTestData.CreateLoadableProject(contentRoot);
        }

        /// <summary>
        /// Sets the pack's exit control to the supplied XML and returns the updated manifest.
        /// </summary>
        /// <param name="project">The test project to edit.</param>
        /// <param name="settings">The settings to include on the exit control.</param>
        /// <returns>The refreshed pack manifest record.</returns>
        protected static ContentPackEditorRecord SetExitLayout(
            ContentPackEditorProject project,
            params XElement[] settings
        )
        {
            ContentPackEditorDocument manifest = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == "Pack/pack.xml")
                .Document;
            XElement pack = XElement.Parse(manifest.Text);
            pack.Element("MainMenuLayout")?.Remove();
            pack.Add(
                new XElement(
                    "MainMenuLayout",
                    new XElement("Control", new XAttribute("ID", "ExitButton"), settings)
                )
            );
            project.SetDocumentText(manifest, pack.ToString());
            return project
                .GetCatalogs()
                .Single(catalog => catalog.Document == manifest)
                .DocumentRecord;
        }

        /// <summary>
        /// Writes a decodable test image with the requested pixel dimensions.
        /// </summary>
        /// <param name="path">The PNG file to create.</param>
        /// <param name="width">The image width in pixels.</param>
        /// <param name="height">The image height in pixels.</param>
        protected static void WriteTestPng(string path, int width, int height)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var image = new UnityEngine.Texture2D(width, height);
            try
            {
                File.WriteAllBytes(path, UnityEngine.ImageConversion.EncodeToPNG(image));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// Creates an inherited working project over the isolated fixture catalogs.
        /// </summary>
        /// <returns>The editable project.</returns>
        protected ContentPackEditorProject CreateWorkingProject()
        {
            return ContentPackEditorStorage.Create(
                contentRoot,
                "base-pack",
                "sample-pack",
                "Sample pack",
                "1.0.0"
            );
        }

        /// <summary>
        /// Writes an isolated inherited fixture document.
        /// </summary>
        /// <param name="relative">The pack-relative filename.</param>
        /// <param name="text">The fixture contents.</param>
        protected void WriteFixtureFile(string relative, string text)
        {
            string path = Path.Combine(contentRoot, "Packs", "BasePack", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        /// <summary>
        /// Updates the base pack manifest used by the current fixture.
        /// </summary>
        /// <param name="update">The manifest mutation.</param>
        protected void UpdateBasePackDefinition(Action<ContentPackDefinition> update)
        {
            string path = Path.Combine(contentRoot, "Packs", "BasePack", "pack.xml");
            ContentPackDefinition definition =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(path);
            update(definition);
            ContentDefinitionSerializer.Serialize(path, definition);
        }

        /// <summary>
        /// Updates the faction manifest used to reference faction-owned fixture documents.
        /// </summary>
        /// <param name="update">The faction manifest mutation.</param>
        protected void UpdateBaseFactionDefinition(Action<ContentFactionDefinition> update)
        {
            const string relativePath = "Factions/Fixture/faction.xml";
            string path = Path.Combine(contentRoot, "Packs", "BasePack", relativePath);
            ContentFactionDefinition definition = File.Exists(path)
                ? ContentDefinitionSerializer.Deserialize<ContentFactionDefinition>(path)
                : new ContentFactionDefinition { ID = "fixture" };
            update(definition);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            ContentDefinitionSerializer.Serialize(path, definition);
            UpdateBasePackDefinition(pack =>
            {
                if (!pack.FactionPaths.Contains(relativePath, StringComparer.Ordinal))
                    pack.FactionPaths.Add(relativePath);
            });
        }

        /// <summary>
        /// Writes the minimal installed inheritance source for each test.
        /// </summary>
        private void WriteBasePack()
        {
            string packRoot = Path.Combine(contentRoot, "Packs", "BasePack");
            ContentDefinitionSerializer.Serialize(
                Path.Combine(packRoot, "pack.xml"),
                new ContentPackDefinition
                {
                    ID = "base-pack",
                    Version = "1.0.0",
                    DisplayName = "Base pack",
                    DefaultScenarioID = "standard",
                    MainMenuMusicPath = "Application/Audio/menu",
                    PlanetSectorsPath = "Data/units.xml",
                    BuildingsPath = "Data/units.xml",
                    GameEventsPath = "Data/units.xml",
                    MessageDefinitionsPath = "Data/units.xml",
                    EncyclopediaEntriesPath = "Data/units.xml",
                    ThemePaths = new() { "Data/neutral.xml" },
                }
            );
            File.WriteAllText(Path.Combine(packRoot, "Data", "units.xml"), "<Units />");
            File.WriteAllText(
                Path.Combine(packRoot, "Data", "neutral.xml"),
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID></FactionTheme></FactionThemes>"
            );
        }
    }
}
