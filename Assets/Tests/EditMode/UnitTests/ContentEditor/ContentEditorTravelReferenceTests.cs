using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorTravelReferenceTests : ContentPackEditorTestBase
    {
        [Test]
        public void ResolveUnitPattern_RecordedOlderParent_UsesTheProjectsResolvedReference()
        {
            using var project = CreateLoadableProject();
            var record = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(unit => unit.Kind == "Officer");
            string oldRoot = Path.Combine(contentRoot, "Packs", "BasePack");
            string source = Path.Combine(oldRoot, record.Catalog.Document.Address[5..]);
            XElement xml = XElement.Load(source);
            XElement unit = ContentXmlOverrides.FindEquivalent(record.Element, xml);
            unit.SetElementValue("GalacticTravelImagePath", "Pack/Images/travel");
            unit.SetElementValue("GalacticImagePath", "Pack/Images/display");
            xml.Save(source);
            WriteFixtureFile("Images/travel.png", "Old travel image");
            WriteFixtureFile("Images/display.png", "Old display image");
            string newer = Path.Combine(contentRoot, "Packs", "NewerBase");
            foreach (
                string file in Directory.EnumerateFiles(oldRoot, "*", SearchOption.AllDirectories)
            )
            {
                string target = Path.Combine(newer, Path.GetRelativePath(oldRoot, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
            string manifest = Path.Combine(newer, "pack.xml");
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                manifest
            );
            definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(manifest, definition);
            new ContentInstallationRegistry
            {
                PackBindings = new[]
                {
                    new ContentPackBinding
                    {
                        ID = project.ID,
                        Version = project.Version,
                        Parents = new[]
                        {
                            new ContentPackDependency { ID = "base-pack", Version = "1.0.0" },
                        },
                    },
                },
            }.Write(contentRoot);

            var pattern = ContentEditorTravelReference.ResolveUnitPattern(
                project,
                record,
                "GalacticTravelImagePath",
                "GalacticImagePath"
            );

            Assert.That(pattern.Image, Is.EqualTo(Path.Combine(oldRoot, "Images", "travel.png")));
            Assert.That(
                pattern.Subject,
                Is.EqualTo(Path.Combine(oldRoot, "Images", "display.png"))
            );
        }

        [TestCase("1.0.0", true, false)]
        [TestCase("1.0.0", true, true)]
        [TestCase("2.0.0", false, false)]
        public void ResolveUnitPattern_StandaloneWorkingVersion_UsesOnlyAnAvailableExactReference(
            string version,
            bool expected,
            bool retained
        )
        {
            using var project = CreateLoadableProject();
            var record = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(unit => unit.Kind == "Officer");
            string source = Path.Combine(
                contentRoot,
                "Packs",
                "BasePack",
                record.Catalog.Document.Address[5..]
            );
            XElement xml = XElement.Load(source);
            XElement unit = ContentXmlOverrides.FindEquivalent(record.Element, xml);
            unit.SetElementValue("GalacticTravelImagePath", "Pack/Images/travel");
            unit.SetElementValue("GalacticImagePath", "Pack/Images/display");
            xml.Save(source);
            WriteFixtureFile("Images/travel.png", "Travel image");
            WriteFixtureFile("Images/display.png", "Display image");
            project.Definition.ID = "base-pack";
            project.Definition.BasePackID = null;
            project.Definition.InheritedPacks = null;
            project.Definition.Version = version;

            if (retained)
            {
                var store = new ModPackageStore(contentRoot, new ThunderstoreClient());
                string target = Path.Combine(
                    Path.GetDirectoryName(store.Catalog.CachePath),
                    "retained",
                    "base-release"
                );
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                Directory.Move(Path.Combine(contentRoot, "Packs", "BasePack"), target);
            }

            var pattern = ContentEditorTravelReference.ResolveUnitPattern(
                project,
                record,
                "GalacticTravelImagePath",
                "GalacticImagePath"
            );

            Assert.That(pattern.Image != null, Is.EqualTo(expected));
            Assert.That(pattern.Subject != null, Is.EqualTo(expected));
        }
    }
}
