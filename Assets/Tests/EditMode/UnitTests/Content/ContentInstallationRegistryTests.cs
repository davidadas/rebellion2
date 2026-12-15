using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentInstallationRegistryTests
    {
        private string _root;

        /// <summary>
        /// Creates an isolated installation metadata directory.
        /// </summary>
        [SetUp]
        public void SetUp() =>
            _root = Path.Combine(
                Path.GetTempPath(),
                "installation-records-" + Guid.NewGuid().ToString("N"),
                "Content"
            );

        /// <summary>
        /// Removes only the installation created by this fixture.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            string directory = Directory.GetParent(_root).FullName;
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }

        [Test]
        public void Read_MissingRegistry_ReturnsAnEmptyInstallation()
        {
            var registry = ContentInstallationRegistry.Read(_root);

            Assert.That(registry.Packages, Is.Empty);
            Assert.That(registry.GetPackDependencies("child", "1.0.0"), Is.Null);
        }

        [Test]
        public void Read_ExistingRegistrySchema_PreservesExactParentReleases()
        {
            WriteRecords(
                "{\"FormatVersion\":1,\"Revision\":\"published\",\"Packages\":[],\"PackBindings\":[{\"ID\":\"child\",\"Version\":\"1.0.0\",\"Parents\":[{\"_id\":\"parent\",\"_version\":\"1.0.7\"}]},{\"ID\":\"child\",\"Version\":\"2.0.0\",\"Parents\":[{\"_id\":\"parent\",\"_version\":\"1.0.8\"}]}]}"
            );

            var registry = ContentInstallationRegistry.Read(_root);

            Assert.That(
                registry.GetPackDependencies("child", "1.0.0").Single().Version,
                Is.EqualTo("1.0.7")
            );
            Assert.That(
                registry.GetPackDependencies("child", "2.0.0").Single().Version,
                Is.EqualTo("1.0.8")
            );
            Assert.That(registry.Revision, Is.EqualTo("published"));
        }

        [Test]
        public void Write_CompleteSnapshot_RoundTripsOwnershipAndParentRecords()
        {
            var registry = new ContentInstallationRegistry
            {
                Revision = "committed",
                Packages = new[]
                {
                    new InstalledModPackage { PackageID = "Author-Package", Version = "9.0.0" },
                },
                PackBindings = new[]
                {
                    new ContentPackBinding
                    {
                        ID = "child",
                        Version = "1.0.0",
                        Parents = new[]
                        {
                            new ContentPackDependency { ID = "parent", Version = "1.0.7" },
                        },
                    },
                },
            };

            registry.Write(_root);
            var reopened = ContentInstallationRegistry.Read(_root);

            Assert.That(reopened.Packages.Single().ReleaseID, Is.EqualTo("Author-Package-9.0.0"));
            Assert.That(
                reopened.GetPackDependencies("child", "1.0.0").Single().Version,
                Is.EqualTo("1.0.7")
            );
            Assert.That(reopened.Revision, Is.EqualTo("committed"));
        }

        [TestCase("{\"FormatVersion\":2}")]
        [TestCase("{\"PackBindings\":[{\"ID\":\"child\",\"Version\":\"1.0.0\"}]}")]
        [TestCase(
            "{\"PackBindings\":[{\"ID\":\"child\",\"Version\":\"1.0.0\",\"Parents\":[{\"_id\":\"parent\"}]}]}"
        )]
        [TestCase(
            "{\"PackBindings\":[{\"ID\":\"child\",\"Version\":\"1.0.0\",\"Parents\":[]},{\"ID\":\"child\",\"Version\":\"1.0.0\",\"Parents\":[]}]}"
        )]
        public void Read_InvalidParentRecords_RejectsTheRegistry(string records)
        {
            WriteRecords(records);

            Assert.That(
                () => ContentInstallationRegistry.Read(_root),
                Throws.InstanceOf<InvalidDataException>()
            );
        }

        [Test]
        public void Write_InvalidParentRecords_PreservesPublishedRegistry()
        {
            var registry = new ContentInstallationRegistry { Revision = "previous" };
            registry.Write(_root);
            string previous = File.ReadAllText(ContentInstallationRegistry.GetPath(_root));
            registry.PackBindings = new[] { new ContentPackBinding { ID = "child" } };

            Assert.That(() => registry.Write(_root), Throws.InstanceOf<InvalidDataException>());
            Assert.That(
                File.ReadAllText(ContentInstallationRegistry.GetPath(_root)),
                Is.EqualTo(previous)
            );
        }

        /// <summary>
        /// Writes an existing installation snapshot without using the current writer.
        /// </summary>
        /// <param name="records">The JSON snapshot to read.</param>
        private void WriteRecords(string records)
        {
            string path = ContentInstallationRegistry.GetPath(_root);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, records);
        }
    }
}
