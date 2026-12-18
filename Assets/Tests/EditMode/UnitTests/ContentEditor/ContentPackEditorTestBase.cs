using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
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
                Path.GetTempPath(),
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
        /// Runs assertions while the fixture files can be read but cannot be replaced or deleted.
        /// </summary>
        /// <param name="paths">Existing files in the same temporary directory.</param>
        /// <param name="verify">The operation and assertions requiring a write failure.</param>
        protected static void WithWriteBlocked(string[] paths, Action verify)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                List<FileStream> readers = new();
                try
                {
                    foreach (string path in paths)
                        readers.Add(
                            File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                        );
                    verify();
                }
                finally
                {
                    foreach (FileStream reader in readers)
                        reader.Dispose();
                }
                return;
            }

            string directory = paths
                .Select(path => Path.GetDirectoryName(path))
                .Distinct()
                .Single();
            Assert.AreEqual(0, SetDirectoryPermissions(directory, 320));
            try
            {
                string probe = Path.Combine(directory, "permission-probe");
                try
                {
                    File.WriteAllText(probe, "probe");
                    File.Delete(probe);
                    Assert.Ignore(
                        "The filesystem permits writes despite the directory permission change."
                    );
                }
                catch (UnauthorizedAccessException) { }
                verify();
            }
            finally
            {
                Assert.AreEqual(0, SetDirectoryPermissions(directory, 448));
            }
        }

        /// <summary>
        /// Changes Unix permissions on the isolated test directory.
        /// </summary>
        /// <param name="path">The temporary fixture directory.</param>
        /// <param name="mode">The Unix permission bits.</param>
        /// <returns>Zero on success.</returns>
        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int SetDirectoryPermissions(string path, uint mode);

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
