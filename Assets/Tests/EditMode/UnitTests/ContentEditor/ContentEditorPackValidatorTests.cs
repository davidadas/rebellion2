using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using CacheFixture = Rebellion.Tests.Content.ContentModelCacheTests;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorPackValidatorTests : ContentPackEditorTestBase
    {
        [Test]
        public void GetDeprecatedFieldWarnings_NestedMusicAlias_ReportsOnlyTheAuthoredTheme()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyMusic><AdvantageTrackPath>Pack/Audio/track</AdvantageTrackPath></StrategyMusic>"
                    + "</FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            project.AddFaction();

            var warning = ContentEditorPackValidator.GetDeprecatedFieldWarnings(project).Single();

            Assert.That(warning.Message, Does.Contain("AdvantageTrackPath is deprecated"));
            Assert.That(warning.DocumentAddress, Does.Contain("Factions/NewFaction/"));
            Assert.That(warning.XmlLocation.HasValue, Is.True);
        }

        [Test]
        public void GetDeprecatedFieldWarnings_AuthoredReadAlias_LinksToItsPositionWithoutBlockingSave()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Document.Address == "Pack/pack.xml");
            XElement raw = XElement.Parse(catalog.Document.AuthoredText);
            XElement themes = raw.Element("ThemePaths");
            themes.ReplaceWith(new XElement("NeutralThemePath", themes.Element("Path").Value));
            project.SetXml(
                new ContentEditorXmlScope(
                    catalog.DocumentRecord,
                    XElement.Parse(catalog.Document.AuthoredText),
                    "Content pack",
                    isAuthoredDocument: true
                ),
                raw.ToString()
            );

            ContentEditorValidationIssue warning = ContentEditorPackValidator
                .GetDeprecatedFieldWarnings(project)
                .Single();

            Assert.That(warning.Message, Does.Contain("NeutralThemePath is deprecated"));
            Assert.That(warning.DocumentAddress, Is.EqualTo(catalog.Document.Address));
            Assert.That(warning.XmlLocation.HasValue, Is.True);
            Assert.That(
                XElement.Parse(catalog.Document.AuthoredText).ToString().Split('\n')[
                    warning.XmlLocation.Value.Line - 1
                ],
                Does.Contain("NeutralThemePath")
            );
            Assert.That(warning.BlocksSave, Is.False);
        }

        [TestCase("")]
        [TestCase("<Path/>")]
        [TestCase("<Path>Pack/Audio/track</Path><Path> </Path>")]
        public void GetFieldErrors_EmptyStrategyTrack_IdentifiesThePlaylist(string entries)
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyMusic><DisadvantageTrackPaths>"
                    + entries
                    + "</DisadvantageTrackPaths></StrategyMusic></FactionTheme></FactionThemes>"
            );
            WriteFixtureFile("Audio/track.wav", "recording");
            using var project = CreateWorkingProject();

            var issue = ContentEditorPackValidator
                .GetFieldErrors(project)
                .Single(item =>
                    item.Field?.MemberName == nameof(StrategyMusicTheme.DisadvantageTrackPaths)
                );

            Assert.That(issue.FieldError, Does.Contain("track"));
        }

        [Test]
        public void GetFieldErrors_MissingSituation_ReportsOnlyTheOmittedPlaylist()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyMusic><NeutralTrackPaths><string>Pack/Audio/track</string></NeutralTrackPaths>"
                    + "<AdvantageTrackPath>Pack/Audio/track</AdvantageTrackPath>"
                    + "<StrongAdvantageTrackPaths><Path>Pack/Audio/track</Path></StrongAdvantageTrackPaths>"
                    + "</StrategyMusic></FactionTheme></FactionThemes>"
            );
            WriteFixtureFile("Audio/track.wav", "recording");
            using var project = CreateWorkingProject();

            var issues = ContentEditorPackValidator
                .GetFieldErrors(project)
                .Where(issue => issue.Field?.IsStrategyPlaylist == true)
                .Select(issue => issue.Field.MemberName);

            Assert.That(
                issues,
                Is.EqualTo(new[] { nameof(StrategyMusicTheme.DisadvantageTrackPaths) })
            );
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void GetDeprecatedFieldWarnings_ClassAndMemberAliases_FlagOnlyDeprecatedNames()
        {
            var document = new ContentPackEditorDocument(
                "items.xml",
                "items.xml",
                "items.xml",
                @"<ReadAliasContainer><Items>
                    <CurrentAliasItem CurrentID='one'><CurrentValue>1</CurrentValue></CurrentAliasItem>
                    <LegacyAliasItem LegacyID='two'><LegacyValue>2</LegacyValue></LegacyAliasItem>
                    <DeprecatedAliasItem DeprecatedID='three'><DeprecatedValue>3</DeprecatedValue></DeprecatedAliasItem>
                </Items></ReadAliasContainer>"
            );

            var warnings = ContentEditorPackValidator.GetDeprecatedFieldWarnings(null, document);
            Assert.That(warnings.Count, Is.EqualTo(3));
            foreach (
                string name in new[] { "DeprecatedAliasItem", "DeprecatedID", "DeprecatedValue" }
            )
            {
                var warning = warnings.Single(item =>
                    item.Message.Contains(name + " is deprecated")
                );
                Assert.IsFalse(warning.BlocksSave);
                Assert.That(warning.XmlLocation.HasValue, Is.True);
            }
        }

        [Test]
        public void GetDeprecatedFieldWarnings_EmptyClassAlias_WarnsAtTheAuthoredElement()
        {
            var document = new ContentPackEditorDocument(
                "events.xml",
                "events.xml",
                "events.xml",
                "<GameEvent><Triggers><UnitCreated/><UnitQueuedForProduction/></Triggers></GameEvent>"
            );
            var warning = ContentEditorPackValidator
                .GetDeprecatedFieldWarnings(null, document)
                .Single();

            Assert.That(warning.Message, Does.Contain("UnitCreated is deprecated"));
            Assert.That(warning.XmlLocation.Value.Line, Is.EqualTo(3));
        }

        [Test]
        public void GetFieldErrors_CapitalShipWithoutRoles_PointsToTheRequiredClassification()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord ship = Records(project)
                .First(record => record.Kind == "CapitalShip");
            XElement replacement = new(ship.Element);
            replacement.Element("Roles").Remove();
            project.SetXml(
                new ContentEditorXmlScope(ship, ship.Element, ship.Name),
                replacement.ToString()
            );

            ContentEditorValidationIssue issue = ContentEditorPackValidator
                .GetFieldErrors(project)
                .Single(item => item.Field.MemberName == "Roles");

            Assert.That(issue.Field.Record.Key, Is.EqualTo(ship.Key));
            Assert.That(issue.FieldError, Is.EqualTo("Choose at least one role."));
        }

        [TestCase("0.20", "Far", "LOD 2")]
        [TestCase("0", "Far", "LOD 2")]
        [TestCase("NaN", "Far", "LOD 2")]
        [TestCase("0.10", "Farr", "Farr")]
        public void GetFieldErrors_TwoShipsShareModel_IdentifiesInvalidSecondShip(
            string cutoff,
            string scene,
            string message
        )
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            CacheFixture.WriteTexturedDetails(project.PackRootPath, -1);
            var ships = Records(project)
                .Where(record => record.Kind == "CapitalShip")
                .Take(2)
                .ToArray();
            SetShipLevels(project, ships[0], "<LevelOfDetail><Scene>Near</Scene></LevelOfDetail>");
            SetShipLevels(
                project,
                Records(project).Single(record => record.Key == ships[1].Key),
                "<LevelOfDetail><Scene>Near</Scene></LevelOfDetail><LevelOfDetail><MaxScreenHeight>0.15</MaxScreenHeight><Scene>Middle</Scene></LevelOfDetail>"
                    + $"<LevelOfDetail><MaxScreenHeight>{cutoff}</MaxScreenHeight><Scene>{scene}</Scene></LevelOfDetail>"
            );

            var issue = ContentEditorPackValidator.GetFieldErrors(project).Single();
            Assert.That(issue.Field.Record.Key, Is.EqualTo(ships[1].Key));
            Assert.That(issue.FieldError, Does.Contain(message));
        }

        [TestCase("NaN")]
        [TestCase("Infinity")]
        public void GetFieldErrors_FirstLevelHasNonfiniteCutoff_IdentifiesLevelZero(string cutoff)
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            CacheFixture.WriteTexturedDetails(project.PackRootPath, -1);
            var ship = Records(project).First(record => record.Kind == "CapitalShip");
            SetShipLevels(
                project,
                ship,
                $"<LevelOfDetail><Scene>Near</Scene><MaxScreenHeight>{cutoff}</MaxScreenHeight></LevelOfDetail>"
            );
            var issue = ContentEditorPackValidator.GetFieldErrors(project).Single();
            Assert.That(issue.Field.Record.Key, Is.EqualTo(ship.Key));
            Assert.That(issue.FieldError, Does.Contain("LOD 0"));
        }

        [Test]
        public async Task ValidateAsync_TwoShipsShareModel_RejectsEmptySceneSelectedBySecondShipAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            CacheFixture.WriteTexturedDetails(project.PackRootPath, -1);
            CacheFixture.RewriteTriangle(
                project.PackRootPath,
                glb => ((Newtonsoft.Json.Linq.JObject)glb["nodes"][2]).Property("mesh").Remove()
            );
            var ships = Records(project)
                .Where(record => record.Kind == "CapitalShip")
                .Take(2)
                .ToArray();
            SetShipLevels(project, ships[0], "<LevelOfDetail><Scene>Near</Scene></LevelOfDetail>");
            SetShipLevels(
                project,
                Records(project).Single(record => record.Key == ships[1].Key),
                "<LevelOfDetail><Scene>Near</Scene></LevelOfDetail><LevelOfDetail><MaxScreenHeight>0.15</MaxScreenHeight><Scene>Far</Scene></LevelOfDetail>"
            );
            ContentPackEditorStorage.Save(project);

            var issue = ContentEditorValidationIssue.FromException(
                await GetValidationErrorAsync(project)
            );
            Assert.That(issue.Field.Record.Key, Is.EqualTo(ships[1].Key));
            Assert.That(issue.Message, Does.Contain("LOD 1"));
            Assert.That(issue.Message, Does.Contain("no mesh geometry"));
        }

        [Test]
        public async Task ValidateAsync_FighterHasSpriteFallback_AcceptsMissingSceneAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            CacheFixture.WriteTexturedDetails(project.PackRootPath, -1);
            SetShipLevels(
                project,
                Records(project).First(record => record.Kind == "Starfighter"),
                "<LevelOfDetail><Scene>Near</Scene></LevelOfDetail><LevelOfDetail><MaxScreenHeight>0.15</MaxScreenHeight><Scene>Sprite</Scene>"
                    + "<SpritePaths><Path>Pack/hull.png</Path></SpritePaths></LevelOfDetail>"
            );
            ContentPackEditorStorage.Save(project);

            await ContentEditorPackValidator.ValidateAsync(project);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ValidateFields_DuplicateAuthoredTypeID_ReportsIdentifierAndFile(
            bool attributeIdentity
        )
        {
            var overlay = CreateShipOverlay(true, attributeIdentity);
            Assert.AreEqual(
                1,
                XElement
                    .Parse(
                        overlay
                            .Project.Documents.Single(document =>
                                document.Address == overlay.Address
                            )
                            .Text
                    )
                    .Elements("CapitalShip")
                    .Count(record =>
                        ((string)record.Element("TypeID") ?? (string)record.Attribute("TypeID"))
                        == overlay.TypeID
                    )
            );

            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                ContentEditorPackValidator.ValidateFields(overlay.Project)
            );

            StringAssert.Contains("Duplicate TypeID", error.Message);
            StringAssert.Contains(overlay.TypeID, error.Message);
            StringAssert.Contains(overlay.Address, error.Message);
        }

        [Test]
        public void ValidateFields_SingleOverrideOfInheritedTypeID_Passes()
        {
            var overlay = CreateShipOverlay(false, false);

            Assert.DoesNotThrow(() => ContentEditorPackValidator.ValidateFields(overlay.Project));
        }

        [Test]
        public async Task ValidateAsync_UnknownFactionInSavedXml_RejectsThePackAsync()
        {
            WriteFixtureFile(
                "Data/officers.xml",
                "<Officers><Officer><TypeID>one</TypeID><RecruitingFactionInstanceIDs><string>missing</string></RecruitingFactionInstanceIDs></Officer></Officers>"
            );
            UpdateBaseFactionDefinition(faction => faction.OfficersPath = "Data/officers.xml");
            ContentPackEditorProject project = CreateWorkingProject();
            ArgumentException error = await ExpectFailureAsync<ArgumentException>(() =>
                ContentEditorPackValidator.ValidateAsync(project)
            );
            ContentPackEditorRecord record = Records(project).Single(item => item.ID == "one");
            ContentPackEditorField field = record.GetField("RecruitingFactionInstanceIDs");
            ContentPackEditorField errorField = ContentEditorValidationIssue
                .FromException(error)
                .Field;
            Assert.AreEqual(field.Record.Key, errorField.Record.Key);
            Assert.AreEqual(field.Name, errorField.Name);
            StringAssert.Contains(record.Catalog.Document.Address, error.Message);
            StringAssert.Contains(record.ID, error.Message);
            StringAssert.Contains(field.Caption, error.Message);
            StringAssert.Contains("Choose a listed faction.", error.Message);
            StringAssert.DoesNotContain("Parameter name", error.Message);
        }

        [Test]
        public async Task ValidateAsync_InvalidSavedEnum_ReportsFieldAndValueAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord record = Records(project).First(item => item.Kind == "Officer");
            RewriteField(project, record, "CurrentRank", "UnknownRank");
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains(record.Catalog.Document.Address, error.Message);
            StringAssert.Contains(record.ID, error.Message);
            StringAssert.Contains("Current rank", error.Message);
            StringAssert.Contains("'UnknownRank' is not an available option", error.Message);
            StringAssert.DoesNotContain("Parameter name", error.Message);
        }

        [TestCase("ImagePath")]
        [TestCase("AnimationImagePath")]
        [TestCase("PressedImagePath")]
        public void GetFieldErrors_OnlyExitSettingIsMissingArtwork_IdentifiesImage(string member)
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            SetExitLayout(project, new XElement(member, "Pack/Assets/missing.png"));

            var issue = ContentEditorPackValidator.GetFieldErrors(project).Single();

            Assert.AreEqual(member, issue.Field.MemberName);
            Assert.AreEqual("ExitButton", (string)issue.Field.Container.Attribute("ID"));
            StringAssert.Contains("File not found", issue.Message);
        }

        [TestCase(121, 100)]
        [TestCase(120, 101)]
        public void GetFieldErrors_MisalignedExitSheet_ReportsRequiredGrid(int width, int height)
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            WriteTestPng(Path.Combine(project.PackRootPath, "Assets", "exit.png"), width, height);
            SetExitLayout(
                project,
                new XElement("X", 25),
                new XElement("AnimationImagePath", "Pack/Assets/exit.png")
            );

            var issue = ContentEditorPackValidator.GetFieldErrors(project).Single();

            Assert.AreEqual("AnimationImagePath", issue.Field.MemberName);
            StringAssert.Contains("6 columns and 5 rows", issue.Message);
        }

        [Test]
        public void GetFieldErrors_ExitImageAndAnimation_ReportsConflictingArtwork()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            WriteTestPng(Path.Combine(project.PackRootPath, "Assets", "exit.png"), 120, 100);
            SetExitLayout(
                project,
                new XElement("ImagePath", "Pack/Assets/exit.png"),
                new XElement("AnimationImagePath", "Pack/Assets/exit.png")
            );

            var issue = ContentEditorPackValidator.GetFieldErrors(project).Single();

            Assert.AreEqual("AnimationImagePath", issue.Field.MemberName);
            StringAssert.Contains("static image", issue.Message);
        }

        [Test]
        public void GetFieldErrors_ExitSheetAndPressedImage_AcceptsBoth()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            WriteTestPng(Path.Combine(project.PackRootPath, "Assets", "exit.png"), 120, 100);
            WriteTestPng(Path.Combine(project.PackRootPath, "Assets", "pressed.png"), 19, 19);
            SetExitLayout(
                project,
                new XElement("AnimationImagePath", "Pack/Assets/exit.png"),
                new XElement("PressedImagePath", "Pack/Assets/pressed.png")
            );

            Assert.IsEmpty(ContentEditorPackValidator.GetFieldErrors(project));
        }

        [Test]
        public void GetFieldErrors_MultipleInvalidSavedFields_ReturnsEveryFailure()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord[] officers = Records(project)
                .Where(item => item.Kind == "Officer")
                .Take(2)
                .ToArray();
            RewriteField(project, officers[0], "CurrentRank", "UnknownRankOne");
            RewriteField(project, officers[1], "CurrentRank", "UnknownRankTwo");
            ContentPackEditorStorage.Save(project);

            IReadOnlyList<ContentEditorValidationIssue> issues =
                ContentEditorPackValidator.GetFieldErrors(project);

            Assert.AreEqual(2, issues.Count);
            Assert.That(issues, Has.Some.Property("Message").Contains("UnknownRankOne"));
            Assert.That(issues, Has.Some.Property("Message").Contains("UnknownRankTwo"));
            Assert.That(issues.All(issue => issue.Field.MemberName == "CurrentRank"), Is.True);
        }

        [Test]
        public void GetFieldErrors_UnsavedField_ReportsTheWorkingValueWithoutSaving()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord officer = Records(project)
                .First(item => item.Kind == "Officer");
            RewriteField(project, officer, "CurrentRank", "UnsavedUnknownRank");

            IReadOnlyList<ContentEditorValidationIssue> issues =
                ContentEditorPackValidator.GetFieldErrors(project);

            Assert.That(issues, Has.Some.Property("Message").Contains("UnsavedUnknownRank"));
            Assert.IsTrue(project.IsDirty);
        }

        [Test]
        public async Task ValidateAsync_CancelledBeforeStartup_ReturnsControlAndPreservesTheProjectAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            Task pending = ContentEditorPackValidator.ValidateAsync(
                project,
                cancellationToken: cancellation.Token
            );
            Assert.IsFalse(pending.IsCompleted);

            cancellation.Cancel();
            try
            {
                await pending;
                Assert.Fail("Validation must observe cancellation.");
            }
            catch (OperationCanceledException) { }

            Assert.IsFalse(project.IsDirty);
            Assert.AreEqual(
                1,
                Directory
                    .EnumerateFiles(project.PackRootPath, "*", SearchOption.AllDirectories)
                    .Count()
            );
        }

        [Test]
        public async Task ValidateAsync_NewFactionWithoutSetup_NamesTheFactionAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord faction = project.AddFaction();
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains(
                $"Missing starting setup for faction '{faction.ID}'",
                error.Message
            );
        }

        [Test]
        public async Task ValidateAsync_UnreadableImage_LinksToTheReferencingFieldAsync()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord officer = Records(project)
                .First(item => item.Kind == "Officer");
            File.WriteAllText(
                Path.Combine(project.PackRootPath, "broken.png"),
                "Invalid image data"
            );
            RewriteField(project, officer, "DisplayImagePath", "Pack/broken.png");
            ContentPackEditorStorage.Save(project);

            ContentEditorValidationIssue issue = ContentEditorValidationIssue.FromException(
                await GetValidationErrorAsync(project)
            );

            StringAssert.Contains("Media could not be loaded: Pack/broken.png", issue.Message);
            Assert.AreEqual(officer.Key, issue.Field.Record.Key);
            Assert.AreEqual("DisplayImagePath", issue.Field.MemberName);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("removed-planet")]
        public void GetFieldErrors_InvalidFixedStartingPlanet_LinksToTheAffectedRow(string planetID)
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument generation = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starting setup")
                .Document;
            XDocument xml = XDocument.Parse(generation.Text);
            XElement row = new XElement("StartingPlanet", new XElement("Loyalty", 43));
            row.SetElementValue("PlanetTypeID", planetID);
            xml.Descendants("StartingPlanets").Last().Add(row);
            project.SetDocumentText(generation, xml.ToString());

            ContentEditorValidationIssue issue = ContentEditorPackValidator
                .GetFieldErrors(project)
                .Single(item => item.Field?.MemberName == "PlanetTypeID");

            Assert.That(issue.Message, Does.Contain("Choose a starting planet."));
            Assert.That(issue.Field.Container.Element("Loyalty")?.Value, Is.EqualTo("43"));
        }

        [Test]
        public void GetFieldErrors_RandomRimStartingPlanet_AllowsAnEmptyPlanet()
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument generation = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starting setup")
                .Document;
            XDocument xml = XDocument.Parse(generation.Text);
            xml.Descendants("StartingPlanets")
                .Last()
                .Add(new XElement("StartingPlanet", new XElement("PickFromRim", true)));
            project.SetDocumentText(generation, xml.ToString());

            Assert.That(
                ContentEditorPackValidator
                    .GetFieldErrors(project)
                    .Any(issue => issue.Field?.MemberName == "PlanetTypeID"),
                Is.False
            );
        }

        [Test]
        public async Task ValidateAsync_MissingStartingOfficer_RejectsContentThatCannotStartAGameAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorCatalog generation = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Starting setup");
            XDocument xml = XDocument.Parse(generation.Document.Text);
            xml.Descendants("OfficerInstanceID").First().Value = "missing-starting-officer";
            project.SetDocumentText(generation.Document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains("missing-starting-officer", error.Message);
        }

        [Test]
        public async Task ValidateAsync_PlanetWithMissingArtwork_RejectsTheNestedReferenceAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorCatalog map = project.GetCatalogs().First(catalog => catalog.IsMap);
            XDocument xml = XDocument.Parse(map.Document.Text);
            xml.Descendants("Planet")
                .First()
                .SetElementValue("DisplayImagePath", "Pack/missing-planet-art.png");
            project.SetDocumentText(map.Document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains("File not found", error.Message);
        }

        [TestCase("weighted unit")]
        [TestCase("weighted building")]
        [TestCase("fleet cargo")]
        [TestCase("fleet ship")]
        [TestCase("fleet destination")]
        public async Task ValidateAsync_UnselectedGenerationReference_RejectsTheMissingTargetAsync(
            string location
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorCatalog generation = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Starting setup");
            XDocument xml = XDocument.Parse(generation.Document.Text);
            if (location == "weighted building")
                xml.Descendants("CoreFacilityTable")
                    .First()
                    .AddFirst(
                        new XElement(
                            "WeightedFacilityEntry",
                            new XElement("CumulativeWeight", 0),
                            new XElement("TypeID", "missing-generation-reference")
                        )
                    );
            XElement target = location switch
            {
                "weighted unit" => xml.Descendants("WeightedUnitEntry")
                    .First()
                    .Descendants("TypeID")
                    .First(),
                "weighted building" => xml.Descendants("WeightedFacilityEntry")
                    .First(entry => entry.Element("TypeID") != null)
                    .Element("TypeID"),
                "fleet cargo" => xml.Descendants("Cargo").First().Descendants("TypeID").First(),
                "fleet ship" => xml.Descendants("FixedFleetShip").First().Element("TypeID"),
                _ => xml.Descendants("FixedFleet").First().Element("PlanetTypeID"),
            };
            target.Value = "missing-generation-reference";
            project.SetDocumentText(generation.Document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains("missing-generation-reference", error.Message);
        }

        [Test]
        public async Task ValidateAsync_CrossCategoryDuplicateUnitType_RejectsTheAmbiguousFactoryLookupAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorCatalog fighters = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Starfighters");
            string shipType = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First()
                .ID;
            XDocument xml = XDocument.Parse(fighters.Document.Text);
            xml.Descendants("Starfighter").First().SetElementValue("TypeID", shipType);
            project.SetDocumentText(fighters.Document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains("Duplicate unit TypeID", error.Message);
        }

        [TestCase("Building", "ConstructionCost", -1)]
        [TestCase("CapitalShip", "ConstructionCost", -1)]
        [TestCase("Starfighter", "ConstructionCost", -1)]
        [TestCase("Regiment", "ConstructionCost", -1)]
        [TestCase("SpecialForce", "ConstructionCost", -1)]
        [TestCase("Building", "MaintenanceCost", -1)]
        [TestCase("CapitalShip", "MaintenanceCost", -1)]
        [TestCase("Starfighter", "MaintenanceCost", -1)]
        [TestCase("Regiment", "MaintenanceCost", -1)]
        [TestCase("SpecialForce", "MaintenanceCost", -1)]
        [TestCase("Building", "ProcessRate", -1)]
        [TestCase("CapitalShip", "RegimentCapacity", -1)]
        [TestCase("Officer", "JediProbability", -1)]
        [TestCase("Officer", "JediProbability", 101)]
        [TestCase("Officer", "ForceValue", -32769)]
        [TestCase("Officer", "ForceValue", 32768)]
        [TestCase("Officer", "ForceTrainingAdjustment", -32769)]
        [TestCase("Officer", "ForceTrainingAdjustment", 32768)]
        public async Task ValidateAsync_InvalidSavedNumericValue_RejectsTheFieldAsync(
            string kind,
            string member,
            int value
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord record = Records(project).First(item => item.Kind == kind);
            RewriteField(project, record, member, value);
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains(record.GetField(member).Name, error.Message);
            StringAssert.Contains(record.ID, error.Message);
            StringAssert.Contains(record.Catalog.Document.Address, error.Message);
        }

        [TestCase("Capacity")]
        [TestCase("RechargeRate")]
        public void SetField_NegativeShieldRating_RejectsTheEdit(string member)
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = Records(project)
                .First(record => record.Kind == "CapitalShip")
                .GetFields()
                .Single(field =>
                    field.Container?.Name.LocalName == "ShieldGenerator"
                    && field.MemberName == member
                );

            Assert.That(() => project.SetField(field, "-1"), Throws.ArgumentException);
        }

        [TestCase("Building", "ConstructionCost", 0)]
        [TestCase("Building", "MaintenanceCost", 0)]
        [TestCase("Building", "ProcessRate", 0)]
        [TestCase("CapitalShip", "RegimentCapacity", 0)]
        [TestCase("Officer", "JediProbability", 0)]
        [TestCase("Officer", "JediProbability", 100)]
        [TestCase("Officer", "ForceValue", -32768)]
        [TestCase("Officer", "ForceValue", 32767)]
        [TestCase("Officer", "ForceTrainingAdjustment", -32768)]
        [TestCase("Officer", "ForceTrainingAdjustment", 32767)]
        public void SetField_NumericBoundary_PreservesTheAuthoredValue(
            string kind,
            string member,
            int value
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = Records(project)
                .First(item => item.Kind == kind)
                .GetField(member);

            project.SetField(field, value.ToString(CultureInfo.InvariantCulture));

            Assert.AreEqual(value.ToString(CultureInfo.InvariantCulture), field.Value);
        }

        [TestCase(-1)]
        [TestCase(0)]
        public void SetField_StarfighterBayCapacity_UsesTheInstalledComponent(int value)
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = Records(project)
                .First(item => item.Kind == "CapitalShip")
                .GetFields()
                .First(candidate =>
                    candidate.MemberName == "Capacity"
                    && candidate.Container?.Name == "StarfighterBay"
                );
            string authored = value.ToString(CultureInfo.InvariantCulture);
            if (value < 0)
                Assert.Throws<ArgumentException>(() => project.SetField(field, authored));
            else
            {
                project.SetField(field, authored);
                Assert.AreEqual(authored, field.Value);
            }
        }

        [Test]
        public void SetField_NegativeProductionRate_RejectsWithoutChangingHistory()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorField field = Records(project)
                .First(item => item.ID == "BDFA01")
                .GetField("ProcessRate");
            string previous = field.Value;

            Assert.Throws<ArgumentException>(() => project.SetField(field, "-1"));

            Assert.AreEqual(previous, field.Value);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("FNALL1", "missing", "FNALL1")]
        [TestCase("FNEMP1", "FNALL1", "FNALL1")]
        public async Task ValidateAsync_InvalidThemeKeys_RejectsBeforeOpeningTheUiAsync(
            string previous,
            string replacement,
            string expected
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord theme = Records(project)
                .First(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == previous
                );
            project.SetField(theme.GetField("FactionInstanceID"), replacement);
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains(expected, error.Message);
        }

        [TestCase("Energy", "energy")]
        [TestCase("RawMaterials", "raw-material")]
        public async Task ValidateAsync_InvertedResourceRange_RejectsTheProfileAsync(
            string member,
            string expected
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorDocument document = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Starting setup")
                .Document;
            XDocument xml = XDocument.Parse(document.Text);
            xml.Descendants(member + "Min").First().Value = "11";
            xml.Descendants(member + "Max").First().Value = "10";
            project.SetDocumentText(document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            Exception error = await GetValidationErrorAsync(project);

            StringAssert.Contains(expected, error.Message);
        }

        [Test]
        public async Task ValidateAsync_ZeroProducerRate_ReturnsAWarningAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            project.SetField(
                Records(project).First(item => item.ID == "BDFA01").GetField("ProcessRate"),
                "0"
            );
            ContentPackEditorStorage.Save(project);

            IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
                project
            );

            Assert.That(
                warnings,
                Has.Some.Contains("Building 'BDFA01' has a zero production rate")
            );
        }

        [TestCase("BDFA01", true)]
        [TestCase("BDHQ01", false)]
        public async Task ValidateAsync_EmptyManufacturingFactions_WarnsForOrdinaryBuildingsOnlyAsync(
            string typeID,
            bool warns
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            project.SetFieldValues(
                Records(project)
                    .First(item => item.ID == typeID)
                    .GetField("ManufacturingFactionInstanceIDs"),
                Array.Empty<string>()
            );
            ContentPackEditorStorage.Save(project);

            IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
                project
            );

            Assert.That(
                warnings.Any(warning =>
                    warning.Contains($"Product '{typeID}' has no allowed manufacturing factions")
                ),
                Is.EqualTo(warns)
            );
        }

        [Test]
        public async Task ValidateAsync_UnrestrictedManufacturing_DoesNotWarnAboutMissingFactionsAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord building = Records(project).First(item => item.ID == "BDFA01");
            XDocument xml = XDocument.Parse(building.Catalog.Document.Text);
            xml.Descendants("Building")
                .First(item => item.Element("TypeID")?.Value == building.ID)
                .Element("ManufacturingFactionInstanceIDs")
                .Remove();
            project.SetDocumentText(building.Catalog.Document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
                project
            );

            Assert.That(warnings, Has.None.Contains("Product 'BDFA01'"));
        }

        [Test]
        public async Task ValidateAsync_AllMissionsDisabled_ReturnsAWarningAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord faction = Records(project)
                .First(item =>
                    item.Kind == "Faction" && item.Element.Element("InstanceID")?.Value == "FNALL1"
                );
            project.SetFieldValues(
                faction.GetField("DisallowedMissionTypeIDs"),
                ContentPackEditorFieldSchema.MissionIDs
            );
            ContentPackEditorStorage.Save(project);

            IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
                project
            );

            Assert.That(
                warnings,
                Has.Some.Contains("Faction 'FNALL1' disables every normal mission type")
            );
        }

        [Test]
        public async Task ValidateAsync_PlayableFactionWithoutMusic_LinksToTheThemeAsync()
        {
            using var project = CreateLoadableProject();
            var theme = Records(project)
                .Single(record =>
                    record.Kind == nameof(FactionTheme)
                    && (string)record.Element.Element("FactionInstanceID") == "FNALL1"
                )
                .Catalog.Document;
            var xml = XElement.Parse(theme.Text);
            xml.Descendants("StrategyMusic").Single().Remove();
            project.SetDocumentText(theme, xml.ToString());
            ContentPackEditorStorage.Save(project);

            var error = await ExpectFailureAsync<InvalidDataException>(() =>
                ContentEditorPackValidator.ValidateAsync(project)
            );

            Assert.That(
                ContentEditorValidationIssue.FromException(error).DocumentAddress,
                Is.EqualTo(theme.Address)
            );
        }

        [TestCase("NeutralTracksBetweenStrategicTracks", -1, "cadence")]
        [TestCase("PlanetRatioScale", 0, "scale")]
        [TestCase("NoOpponentPlanetMultiplier", 0, "multiplier")]
        [TestCase("StrongAdvantageMinimumRatio", 200, "thresholds")]
        [TestCase("DisadvantageMaximumRatio", 200, "thresholds")]
        public async Task ValidateAsync_InvalidStrategyMusicSettings_RejectsPlaybackErrorAsync(
            string member,
            int value,
            string detail
        )
        {
            using var project = CreateLoadableProject();
            var theme = Records(project)
                .Single(record =>
                    record.Kind == nameof(FactionTheme)
                    && (string)record.Element.Element("FactionInstanceID") == "FNALL1"
                )
                .Catalog.Document;
            var xml = XElement.Parse(theme.Text);
            xml.Descendants("StrategyMusic").Single().SetElementValue(member, value);
            project.SetDocumentText(theme, xml.ToString());
            ContentPackEditorStorage.Save(project);

            var error = await ExpectFailureAsync<InvalidDataException>(() =>
                ContentEditorPackValidator.ValidateAsync(project)
            );

            Assert.That(error.Message, Does.Contain(detail));
        }

        [Test]
        public async Task ValidateAsync_ZeroBookmarkRows_ReturnsAWarningAsync()
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord theme = Records(project)
                .First(item =>
                    item.Kind == "FactionTheme"
                    && item.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            XDocument xml = XDocument.Parse(theme.Catalog.Document.Text);
            xml.Descendants("FactionTheme")
                .First()
                .Add(
                    new XElement(
                        "StrategyBookmarkLayout",
                        new XElement("ItemHeight", 0),
                        new XElement("ListHeight", 72)
                    )
                );
            project.SetDocumentText(theme.Catalog.Document, xml.ToString());
            ContentPackEditorStorage.Save(project);

            IReadOnlyList<string> warnings = await ContentEditorPackValidator.ValidateAsync(
                project
            );

            Assert.That(
                warnings,
                Has.Some.Contains("Faction theme 'FNALL1' has no usable bookmark rows")
            );
        }

        /// <summary>
        /// Writes a saved ship overlay independently of the editor's effective XML.
        /// </summary>
        /// <param name="duplicate">Whether to split the edits into two records with the same identity.</param>
        /// <param name="attributeIdentity">Whether the authored records use attribute identities.</param>
        /// <returns>The reopened project and the authored identity and address.</returns>
        private (ContentPackEditorProject Project, string TypeID, string Address) CreateShipOverlay(
            bool duplicate,
            bool attributeIdentity
        )
        {
            ContentPackEditorProject project = CreateLoadableProject();
            ContentPackEditorRecord ship = Records(project)
                .First(record => record.Kind == "CapitalShip");
            XElement first = new XElement(
                "CapitalShip",
                new XElement("TypeID", ship.ID),
                new XElement("DisplayName", "Edited ship")
            );
            XElement second = new XElement(
                "CapitalShip",
                new XElement("TypeID", ship.ID),
                new XElement("ResearchOrder", 10)
            );
            if (attributeIdentity)
                foreach (XElement record in new[] { first, second })
                {
                    record.Element("TypeID").Remove();
                    record.SetAttributeValue("TypeID", ship.ID);
                }
            XElement xml = new XElement("CapitalShips", new XAttribute("Inherit", true), first);
            if (duplicate)
                xml.Add(second);
            else
                first.Add(second.Element("ResearchOrder"));
            Directory.CreateDirectory(Path.GetDirectoryName(ship.Catalog.Document.TargetPath));
            File.WriteAllText(ship.Catalog.Document.TargetPath, xml.ToString());
            return (
                ContentPackEditorStorage.OpenFolder(project.ContentRootPath, project.PackRootPath),
                ship.ID,
                ship.Catalog.Document.Address
            );
        }

        /// <summary>
        /// Replaces one ship's model with ordered levels pointing at the shared fixture GLB.
        /// </summary>
        /// <param name="project">The working pack.</param>
        /// <param name="ship">The ship to update.</param>
        /// <param name="levels">The authored detail entries.</param>
        private static void SetShipLevels(
            ContentPackEditorProject project,
            ContentPackEditorRecord ship,
            string levels
        )
        {
            XElement replacement = new(ship.Element);
            replacement.Element("Model")?.Remove();
            replacement.Add(
                XElement.Parse(
                    $"<Model><ModelPath>Pack/triangle</ModelPath><LevelOfDetails>{levels}</LevelOfDetails></Model>"
                )
            );
            project.SetXml(
                new ContentEditorXmlScope(ship, ship.Element, ship.Name),
                replacement.ToString()
            );
        }

        /// <summary>
        /// Enumerates records from the effective inherited project.
        /// </summary>
        /// <param name="project">The independent editable project.</param>
        /// <returns>The authored catalog records.</returns>
        private static IEnumerable<ContentPackEditorRecord> Records(
            ContentPackEditorProject project
        ) => project.GetCatalogs().SelectMany(catalog => catalog.Records);

        /// <summary>
        /// Writes a raw scalar to exercise validation of saved XML independently of form guards.
        /// </summary>
        /// <param name="project">The independent editable project.</param>
        /// <param name="record">The owning definition.</param>
        /// <param name="member">The serialized member to replace.</param>
        /// <param name="value">The authored integer.</param>
        private static void RewriteField(
            ContentPackEditorProject project,
            ContentPackEditorRecord record,
            string member,
            int value
        ) => RewriteField(project, record, member, value.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// Writes a raw scalar to exercise validation of saved XML independently of form guards.
        /// </summary>
        /// <param name="project">The independent editable project.</param>
        /// <param name="record">The owning definition.</param>
        /// <param name="member">The serialized member to replace.</param>
        /// <param name="value">The authored value.</param>
        private static void RewriteField(
            ContentPackEditorProject project,
            ContentPackEditorRecord record,
            string member,
            string value
        )
        {
            XDocument xml = XDocument.Parse(record.Catalog.Document.Text);
            xml.Root.DescendantsAndSelf(record.Element.Name)
                .First(element =>
                    (
                        element.Element("TypeID")?.Value
                        ?? element.Element("InstanceID")?.Value
                        ?? element.Name.LocalName
                    ) == record.ID
                )
                .SetElementValue(member, value);
            project.SetDocumentText(record.Catalog.Document, xml.ToString());
        }

        /// <summary>
        /// Captures a failure from the asynchronous validation API.
        /// </summary>
        /// <param name="project">The invalid project.</param>
        /// <returns>The captured validation exception.</returns>
        private static async Task<Exception> GetValidationErrorAsync(
            ContentPackEditorProject project
        )
        {
            return await ExpectFailureAsync<Exception>(() =>
                ContentEditorPackValidator.ValidateAsync(project)
            );
        }
    }
}
