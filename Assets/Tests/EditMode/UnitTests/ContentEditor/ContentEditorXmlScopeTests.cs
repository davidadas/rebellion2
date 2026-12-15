using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorXmlScopeTests
    {
        private string folder;
        private ContentPackEditorProject project;

        /// <summary>
        /// Creates independent records for scoped XML editing.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "editor-scope-" + Guid.NewGuid().ToString("N")
            );
            project = ContentEditorTestData.CreateProject(folder);
        }

        /// <summary>
        /// Removes only this fixture's authored folder.
        /// </summary>
        [TearDown]
        public void TearDown() => Directory.Delete(folder, true);

        [Test]
        public void SetXml_OneOfficer_PreservesSiblingsAndSupportsSeveralHistorySteps()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            string sibling = catalog.Records[1].Element.ToString();
            string key = catalog.Records[0].Key;
            foreach (string name in new[] { "First edit", "Second edit", "Third edit" })
            {
                ContentPackEditorRecord record = project
                    .GetCatalogs()
                    .SelectMany(item => item.Records)
                    .Single(item => item.Key == key);
                XElement xml = new XElement(record.Element);
                xml.Element("DisplayName").Value = name;
                project.SetXml(ContentEditorXmlScope.Create(record, null).Single(), xml.ToString());
            }
            foreach (string name in new[] { "Second edit", "First edit" })
            {
                Assert.IsTrue(project.Undo());
                Assert.AreEqual(
                    name,
                    project
                        .GetCatalogs()
                        .SelectMany(item => item.Records)
                        .Single(item => item.Key == key)
                        .Name
                );
            }
            Assert.IsTrue(project.Redo());
            Assert.IsTrue(project.Redo());
            catalog = project.GetCatalogs().Single(item => item.Document == catalog.Document);
            Assert.AreEqual(sibling, catalog.Records[1].Element.ToString());
            Assert.IsFalse(File.Exists(catalog.Document.TargetPath));
        }

        [Test]
        public void SetXml_UnknownOfficerMember_PreservesTheWorkingDocument()
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(item => item.Name == "Officers")
                .Records[0];
            string before = officer.Catalog.Document.Text;
            XElement xml = new XElement(officer.Element);
            xml.Add(new XElement("UnknownOfficerField", 1));
            Assert.Throws<InvalidOperationException>(() =>
                project.SetXml(ContentEditorXmlScope.Create(officer, null).Single(), xml.ToString())
            );
            Assert.AreEqual(before, officer.Catalog.Document.Text);
            Assert.IsFalse(project.CanUndo);
        }

        [Test]
        public void Create_LogicalMission_ExcludesUnrelatedRulesAndAiWeights()
        {
            ContentEditorNavigation navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("missions/Diplomacy");
            var scopes = ContentEditorXmlScope.Create(page.Record, page.Fields);
            Assert.IsTrue(scopes.Any(scope => XElement.Parse(scope.Text).Name == "Diplomacy"));
            Assert.IsFalse(
                scopes.Any(scope =>
                    XElement
                        .Parse(scope.Text)
                        .DescendantsAndSelf()
                        .Any(element => element.Name == "AI" || element.Name == "Sabotage")
                )
            );
        }

        [Test]
        public void SetXml_Planet_PreservesItsSectorAndOtherPlanets()
        {
            ContentPackEditorCatalog catalog = project.GetCatalogs().Single(item => item.IsMap);
            ContentPackEditorRecord sector = catalog.Records.First();
            ContentPackEditorRecord planet = sector.Planets.First();
            string sibling = sector.Planets.Skip(1).First().Element.ToString();
            XElement xml = new XElement(planet.Element);
            xml.Element("DisplayName").Value = "Edited planet";
            project.SetXml(ContentEditorXmlScope.Create(planet, null).Single(), xml.ToString());
            sector = project.GetCatalogs().Single(item => item.IsMap).Records.First();
            Assert.AreEqual("Edited planet", sector.Planets.First().Name);
            Assert.AreEqual(sibling, sector.Planets.Skip(1).First().Element.ToString());
        }

        [Test]
        public void SetXml_WhitespaceTraitDisplayName_UsesTheTraitID()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait);
            ContentPackEditorRecord trait = project.AddTrait(catalog);
            string id = trait.ID;
            XElement xml = new XElement(trait.Element);
            xml.Add(new XElement("DisplayName", "\u00a0"));

            project.SetXml(ContentEditorXmlScope.Create(trait, null).Single(), xml.ToString());

            trait = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait)
                .Records.Single(item => item.ID == id);
            Assert.AreEqual(id, trait.Name);
            Assert.AreEqual("New trait", project.GetTraitOptions()[id]);
        }

        [Test]
        public void AddCollectionEntry_TraitModifiers_AddsEditableSignedValuesAndSupportsUndo()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait);
            ContentPackEditorRecord trait = project.AddTrait(catalog);
            ContentPackEditorCollection collection = project.GetCollection(
                trait,
                trait.Element,
                "Modifiers"
            );

            project.AddCollectionEntry(collection);
            Assert.AreEqual(2, collection.Entries.Count);
            XElement modifier = collection.Entries.Last();
            ContentPackEditorField amount = trait
                .GetFields(modifier)
                .Single(field => field.MemberName == "Amount");
            project.SetField(amount, "-10");

            Assert.AreEqual("-10", modifier.Attribute("Amount")?.Value);
            Assert.IsTrue(project.Undo());
            trait = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait)
                .Records.Single(item => item.ID == trait.ID);
            Assert.AreEqual(
                "0",
                trait
                    .Element.Element("Modifiers")
                    .Elements("Modifier")
                    .Last()
                    .Attribute("Amount")
                    ?.Value
            );
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                1,
                project
                    .GetCatalogs()
                    .Single(item => item.CanAddTrait)
                    .Records.Single(item => item.ID == trait.ID)
                    .Element.Element("Modifiers")
                    .Elements("Modifier")
                    .Count()
            );
        }

        [Test]
        public void SetField_OmittedModifierAttribute_AttachesOnlyAfterEditing()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait);
            ContentPackEditorRecord trait = project.AddTrait(catalog);
            project.SetXml(
                ContentEditorXmlScope.Create(trait, null).Single(),
                "<Trait ID=\""
                    + trait.ID
                    + "\"><Modifiers><Modifier Stat=\"Combat\" Percent=\"25\"/></Modifiers></Trait>"
            );
            trait = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait)
                .Records.Single(item => item.ID == trait.ID);
            XElement modifier = trait.Element.Element("Modifiers").Element("Modifier");
            ContentPackEditorField amount = trait
                .GetFields(modifier)
                .Single(field => field.MemberName == "Amount");
            Assert.IsNull(modifier.Attribute("Amount"));

            project.SetField(amount, "-10");

            Assert.AreEqual("-10", modifier.Attribute("Amount")?.Value);
            Assert.AreEqual("25", modifier.Attribute("Percent")?.Value);
        }

        [Test]
        public void GetFields_MissingModifierStat_DoesNotInventAValidRating()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait);
            ContentPackEditorRecord trait = project.AddTrait(catalog);
            project.SetXml(
                ContentEditorXmlScope.Create(trait, null).Single(),
                "<Trait ID=\""
                    + trait.ID
                    + "\"><Modifiers><Modifier Amount=\"10\"/></Modifiers></Trait>"
            );
            trait = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait)
                .Records.Single(item => item.ID == trait.ID);
            XElement modifier = trait.Element.Element("Modifiers").Element("Modifier");

            ContentPackEditorField stat = trait
                .GetFields(modifier)
                .Single(field => field.MemberName == "Stat");

            Assert.AreEqual("None", stat.Value);
            Assert.Throws<ArgumentException>(() => stat.ValidateValues(new[] { "None" }));
            Assert.IsNull(modifier.Attribute("Stat"));
        }

        [Test]
        public void AddTrait_BlankDefinition_UsesNeutralValuesAndCanBeUndone()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.CanAddTrait);
            int count = catalog.Records.Count;
            ContentPackEditorRecord trait = project.AddTrait(catalog);
            Assert.AreEqual("Trait", trait.Kind);
            Assert.IsNull(trait.Element.Element("PersonnelTravelTimePercent"));
            XElement modifier = trait.Element.Element("Modifiers").Elements("Modifier").Single();
            Assert.AreEqual("Leadership", modifier.Attribute("Stat")?.Value);
            Assert.AreEqual("0", modifier.Attribute("Amount")?.Value);
            Assert.IsNull(modifier.Attribute("Percent"));
            Assert.IsNull(trait.Element.Element("LeadershipBonusPercent"));
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                count,
                project.GetCatalogs().Single(item => item.CanAddTrait).Records.Count
            );
        }

        [Test]
        public void SetField_TraitMetadata_AttachesOptionalDescriptionAndImage()
        {
            using ContentPackEditorProject installedProject =
                ContentEditorTestData.CreateLoadableProject(Path.Combine(folder, "Installation"));
            ContentPackEditorRecord trait = installedProject.AddTrait(
                installedProject.GetCatalogs().Single(item => item.CanAddTrait)
            );
            var fields = trait.GetFields(trait.Element);
            ContentPackEditorField description = fields.Single(field =>
                field.MemberName == "Description"
            );
            ContentPackEditorField image = fields.Single(field =>
                field.MemberName == "DisplayImagePath"
            );
            Assert.AreEqual(ContentPackEditorMediaType.Image, image.MediaType);
            Assert.IsNull(trait.Element.Element("Description"));
            Assert.IsNull(trait.Element.Element("DisplayImagePath"));

            string artwork = Path.Combine(installedProject.PackRootPath, "Shared", "Artwork");
            Directory.CreateDirectory(artwork);
            File.WriteAllBytes(Path.Combine(artwork, "trait.png"), Array.Empty<byte>());
            installedProject.SetField(description, "Recovers quickly from injuries.");
            installedProject.SetField(image, "Pack/Shared/Artwork/trait.png");

            Assert.AreEqual(
                "Recovers quickly from injuries.",
                trait.Element.Element("Description")?.Value
            );
            Assert.AreEqual(
                "Pack/Shared/Artwork/trait.png",
                trait.Element.Element("DisplayImagePath")?.Value
            );
        }
    }
}
