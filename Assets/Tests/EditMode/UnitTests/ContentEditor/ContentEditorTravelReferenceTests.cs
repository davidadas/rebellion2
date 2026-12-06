using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorTravelReferenceTests : ContentPackEditorTestBase
    {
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
