using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    public sealed class ContentEditorContentSectionsTests
    {
        private string folder;

        /// <summary>
        /// Creates an isolated folder for authored catalog fixtures.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "editor-sections-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(folder);
        }

        /// <summary>
        /// Removes the fixture-owned catalog folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(folder, true);
        }

        [TestCase("CapitalShips", "CapitalShip")]
        [TestCase("Starfighters", "Starfighter")]
        public void GetShipModelSettings_OmittedBattleSettings_AttachesOnlyWhenEdited(
            string collection,
            string kind
        )
        {
            ContentPackEditorRecord ship = Catalog(
                "ship",
                $"<{collection}><{kind}><TypeID>SHIP01</TypeID><Model><ModelPath>Pack/ship</ModelPath><Scale>1</Scale></Model></{kind}></{collection}>"
            )
                .Records.Single();
            var settings = ContentEditorInspectorLayout.GetShipModelSettings(ship).ToArray();
            var variant = settings.Single(field => field.MemberName == "MaterialVariant");
            var animation = settings.Single(field => field.MemberName == "AnimationClip");
            XElement model = ship.Element.Element("Model");
            Assert.That(model.Element("MaterialVariant"), Is.Null);
            Assert.That(model.Element("AnimationClip"), Is.Null);

            variant.SetValue("Gold");
            animation.SetValue("Engine idle");

            Assert.That(model.Element("MaterialVariant")?.Value, Is.EqualTo("Gold"));
            Assert.That(model.Element("AnimationClip")?.Value, Is.EqualTo("Engine idle"));
        }

        [TestCase(
            nameof(PlanetIcons.XL),
            nameof(FactionTheme.GalaxyBackground),
            nameof(GalaxyBackground.PlanetIcons)
        )]
        [TestCase(
            nameof(GalaxyBackground.UnexploredPlanetIconPath),
            nameof(FactionTheme.GalaxyBackground),
            null
        )]
        [TestCase(
            nameof(PlanetOverlayTheme.GalaxyHeadquartersImagePath),
            nameof(FactionTheme.PlanetOverlayTheme),
            null
        )]
        public void MapMarkerFields_MissingArtwork_AttachesOnlyTheEditedImage(
            string member,
            string group,
            string nestedGroup
        )
        {
            ContentPackEditorRecord theme = Catalog(
                "theme",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID></FactionTheme></FactionThemes>"
            )
                .Records.Single();
            ContentPackEditorField[] fields = ContentEditorContentSections
                .MapMarkerFields(theme)
                .ToArray();
            Assert.That(
                fields.Select(field => field.MediaType),
                Is.All.EqualTo(ContentPackEditorMediaType.Image)
            );
            Assert.IsFalse(theme.Catalog.Document.IsDirty);

            fields.Single(field => field.MemberName == member).SetValue("Pack/test-marker");

            XElement owner = theme.Element.Element(group);
            if (nestedGroup != null)
                owner = owner.Element(nestedGroup);
            XElement marker = owner.Elements().Single();
            Assert.That(marker.Name.LocalName, Is.EqualTo(member));
            Assert.That(marker.Value, Is.EqualTo("Pack/test-marker"));
        }

        [Test]
        public void EncyclopediaFields_MissingEmbeddedData_EditsOnlyTheStandaloneFallback()
        {
            ContentPackEditorCatalog units = Catalog(
                "officers",
                "<Officers><Officer><TypeID>OFF1</TypeID></Officer></Officers>"
            );
            ContentPackEditorCatalog articles = Catalog(
                "articles",
                "<EncyclopediaEntries><EncyclopediaEntry><TypeID>OFF1</TypeID><Description>Old article</Description></EncyclopediaEntry></EncyclopediaEntries>"
            );
            ContentEditorContentSections
                .EncyclopediaFields(units.Records[0], new[] { units, articles })
                .Single(field => field.Group == "Description")
                .SetValue("New article");
            Assert.AreEqual("New article", articles.Records[0].GetField("Description").Value);
            Assert.IsFalse(units.Document.IsDirty);
        }

        [Test]
        public void EncyclopediaFields_NewEntity_OffersOptionalFieldsWithoutWritingAnOverride()
        {
            ContentPackEditorCatalog units = Catalog(
                "officers",
                "<Officers><Officer><TypeID>OFF1</TypeID></Officer></Officers>"
            );
            var fields = ContentEditorContentSections.EncyclopediaFields(
                units.Records[0],
                new[] { units }
            );
            Assert.IsTrue(fields.Any(field => field.Group == "EncyclopediaDescription"));
            Assert.IsTrue(fields.Any(field => field.Group == "EncyclopediaImagePath"));
            Assert.IsFalse(units.Document.IsDirty);
            fields
                .Single(field => field.Group == "EncyclopediaDescription")
                .SetValue("New officer article");
            Assert.AreEqual(
                "New officer article",
                units.Records[0].GetField("EncyclopediaDescription").Value
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EncyclopediaArticleFields_ReorderedXml_PlacesImageBeforeStatsAndDescription(
            bool standalone
        )
        {
            string prefix = standalone ? string.Empty : "Encyclopedia";
            string image = standalone ? "ImagePath" : "EncyclopediaImagePath";
            string kind = standalone ? "EncyclopediaEntry" : "Officer";
            string root = standalone ? "EncyclopediaEntries" : "Officers";
            ContentPackEditorCatalog catalog = Catalog(
                "article-order",
                $"<{root}><{kind}><TypeID>TEST</TypeID>"
                    + $"<{prefix}Description>Article</{prefix}Description>"
                    + $"<{prefix}Stats><EncyclopediaEntryStat><Label>Speed</Label><Value>4</Value>"
                    + $"</EncyclopediaEntryStat></{prefix}Stats>"
                    + $"<{image}>Pack/Art/test</{image}></{kind}></{root}>"
            );
            string before = catalog.Document.Text;

            var fields = ContentEditorContentSections.EncyclopediaArticleFields(catalog.Records[0]);

            CollectionAssert.AreEqual(
                standalone
                    ? new[] { image, "TypeID", prefix + "Stats", prefix + "Description" }
                    : new[] { image, prefix + "Stats", prefix + "Description" },
                fields.Select(field => field.Group).Distinct().ToArray()
            );
            CollectionAssert.AreEqual(
                new[] { "Label", "Value" },
                fields
                    .Where(field => field.Group == prefix + "Stats")
                    .Select(field => field.MemberName)
            );
            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsFalse(catalog.Document.IsDirty);
        }

        [Test]
        public void EncyclopediaFields_FallbackWithoutImage_OffersAnImageOnTheOwningArticle()
        {
            ContentPackEditorCatalog units = Catalog(
                "officers",
                "<Officers><Officer><TypeID>OFF1</TypeID></Officer></Officers>"
            );
            ContentPackEditorCatalog articles = Catalog(
                "articles",
                "<EncyclopediaEntries><EncyclopediaEntry><TypeID>OFF1</TypeID>"
                    + "<Description>Existing article</Description></EncyclopediaEntry></EncyclopediaEntries>"
            );

            ContentPackEditorField image = ContentEditorContentSections
                .EncyclopediaFields(units.Records[0], new[] { units, articles })
                .First();

            Assert.AreEqual("ImagePath", image.MemberName);
            Assert.AreEqual(ContentPackEditorMediaType.Image, image.MediaType);
            Assert.IsFalse(articles.Document.IsDirty);
            Assert.IsNull(articles.Records[0].Element.Element("ImagePath"));
            image.SetValue("Pack/Art/new-image");
            Assert.AreEqual("Pack/Art/new-image", articles.Records[0].GetField("ImagePath").Value);
            Assert.IsNull(units.Records[0].Element.Element("EncyclopediaImagePath"));
            Assert.IsFalse(units.Document.IsDirty);
        }

        [Test]
        public void EncyclopediaArticleFields_EmptyStandaloneArticle_OffersControlsWithoutWritingValues()
        {
            ContentPackEditorCatalog catalog = Catalog(
                "empty-article",
                "<EncyclopediaEntries><EncyclopediaEntry><TypeID>EMPTY</TypeID></EncyclopediaEntry></EncyclopediaEntries>"
            );
            string before = catalog.Document.Text;

            var fields = ContentEditorContentSections.EncyclopediaArticleFields(catalog.Records[0]);

            CollectionAssert.AreEqual(
                new[] { "ImagePath", "TypeID", "Description" },
                fields.Select(field => field.MemberName)
            );
            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsFalse(catalog.Document.IsDirty);
        }

        [TestCase("<EncyclopediaDescription>Embedded article</EncyclopediaDescription>")]
        [TestCase("<EncyclopediaImagePath>Pack/test-image</EncyclopediaImagePath>")]
        [TestCase(
            "<EncyclopediaStats><EncyclopediaEntryStat><Label>Skill</Label><Value>4</Value></EncyclopediaEntryStat></EncyclopediaStats>"
        )]
        public void EncyclopediaFields_AnyEmbeddedData_TakesPriorityOverTheStandaloneArticle(
            string embedded
        )
        {
            ContentPackEditorCatalog units = Catalog(
                "officers",
                "<Officers><Officer><TypeID>OFF1</TypeID>" + embedded + "</Officer></Officers>"
            );
            ContentPackEditorCatalog articles = Catalog(
                "articles",
                "<EncyclopediaEntries><EncyclopediaEntry><TypeID>OFF1</TypeID><Description>Unused fallback</Description></EncyclopediaEntry></EncyclopediaEntries>"
            );
            var fields = ContentEditorContentSections.EncyclopediaFields(
                units.Records[0],
                new[] { units, articles }
            );
            Assert.IsTrue(
                fields.All(field =>
                    field.Group.StartsWith("Encyclopedia", StringComparison.Ordinal)
                )
            );
            fields
                .Single(field => field.Group == "EncyclopediaDescription")
                .SetValue("New embedded article");
            Assert.IsFalse(articles.Document.IsDirty);
            Assert.AreEqual(
                "New embedded article",
                units.Records[0].GetField("EncyclopediaDescription").Value
            );
        }

        [Test]
        public void FactionArtworkFields_ThemeWithoutDefaults_OffersDetachedFieldsUntilEdited()
        {
            ContentPackEditorCatalog themes = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID></FactionTheme></FactionThemes>"
            );
            ContentPackEditorRecord theme = themes.Records.Single();

            ContentPackEditorField[] fields = ContentEditorContentSections
                .FactionArtworkFields(theme)
                .ToArray();

            Assert.AreEqual(3, fields.Count(field => field.Group == "ArtworkDefaults"));
            Assert.IsFalse(themes.Document.IsDirty);
            fields
                .Single(field => field.MemberName == "OfficerBackgroundImagePath")
                .SetValue("Pack/Art/officers.png");
            Assert.AreEqual(
                "Pack/Art/officers.png",
                theme.Element.Element("ArtworkDefaults").Element("OfficerBackgroundImagePath").Value
            );
            Assert.IsNotNull(
                fields.Single(field => field.MemberName == "CapitalShipBackgroundImagePath")
            );
            Assert.IsNotNull(
                fields.Single(field => field.MemberName == "StarfighterBackgroundImagePath")
            );
            Assert.IsTrue(themes.Document.IsDirty);
        }

        [Test]
        public void FactionArtworkFields_VictoryBackground_IsEditableWhenNotYetConfigured()
        {
            ContentPackEditorCatalog themes = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID></FactionTheme></FactionThemes>"
            );
            ContentPackEditorRecord theme = themes.Records.Single();
            ContentPackEditorField field = ContentEditorContentSections
                .FactionArtworkFields(theme)
                .Single(item =>
                    item.MemberName == nameof(FactionTheme.VictoryScreenBackgroundImagePath)
                );

            Assert.IsFalse(themes.Document.IsDirty);
            Assert.IsTrue(ContentEditorContentSections.IsFactionBackgroundField(field));
            Assert.AreEqual(ContentPackEditorMediaType.Image, field.MediaType);
            field.SetValue("Pack/Art/victory.png");
            Assert.AreEqual(
                "Pack/Art/victory.png",
                theme.Element.Element(nameof(FactionTheme.VictoryScreenBackgroundImagePath)).Value
            );
            Assert.IsTrue(themes.Document.IsDirty);
        }

        [Test]
        public void FactionArtworkFields_ConfiguredMedallion_LeavesModelToMainMenuPage()
        {
            ContentPackEditorCatalog themes = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID>"
                    + "<MainMenuMedallionModelPath>Pack/Models/custom-medallion</MainMenuMedallionModelPath>"
                    + "</FactionTheme></FactionThemes>"
            );
            ContentPackEditorRecord theme = themes.Records.Single();

            ContentPackEditorField medallion = theme
                .GetFields()
                .Single(field =>
                    field.MemberName == nameof(FactionTheme.MainMenuMedallionModelPath)
                );

            Assert.AreEqual(ContentPackEditorMediaType.Model, medallion.MediaType);
            Assert.IsFalse(ContentEditorContentSections.IsFactionInterfaceField(medallion));
            Assert.IsFalse(
                ContentEditorContentSections
                    .FactionArtworkFields(theme)
                    .Any(field => field.MemberName == medallion.MemberName)
            );
            Assert.IsFalse(themes.Document.IsDirty);
        }

        [TestCase("facility-research")]
        [TestCase("diplomacy")]
        public void IsFactionInterfaceField_NeutralMissionArtwork_LeavesIconsWithMissions(
            string asset
        )
        {
            ContentPackEditorCatalog themes = Catalog(
                "neutral",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<MissionIcons><Icons>"
                    + "<MissionIconTheme><Key>ResearchFacilityDesign</Key>"
                    + "<LargeImagePath>Pack/Shared/facility-research</LargeImagePath></MissionIconTheme>"
                    + "<MissionIconTheme><Key>Diplomacy</Key>"
                    + "<LargeImagePath>Pack/Shared/diplomacy</LargeImagePath></MissionIconTheme>"
                    + "</Icons></MissionIcons></FactionTheme></FactionThemes>"
            );
            ContentPackEditorField field = themes
                .Records.Single()
                .GetFields()
                .Single(item => item.Value == "Pack/Shared/" + asset);

            Assert.AreEqual(
                false,
                ContentEditorContentSections.IsFactionInterfaceField(field, neutral: true)
            );
            Assert.IsTrue(ContentEditorContentSections.IsFactionArtworkField(field));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IsFactionInterfaceField_ConfirmationDialogArtwork_LeavesArtworkInAdvanced(
            bool neutral
        )
        {
            ContentPackEditorCatalog themes = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID>"
                    + "<ConfirmDialogTheme><BackgroundImagePath>Pack/Factions/Alliance/confirm</BackgroundImagePath>"
                    + "</ConfirmDialogTheme></FactionTheme></FactionThemes>"
            );
            ContentPackEditorField field = themes
                .Records.Single()
                .GetFields()
                .Single(item => item.MemberName == nameof(ConfirmDialogTheme.BackgroundImagePath));

            Assert.IsFalse(ContentEditorContentSections.IsFactionInterfaceField(field, neutral));
            Assert.AreEqual(
                "Advanced",
                ContentEditorContentSections.FactionSection(field, neutral)
            );
        }

        [Test]
        public void FactionSection_SavedGameSlotIcon_UsesAdvancedTab()
        {
            ContentPackEditorRecord theme = Catalog(
                "theme",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID>"
                    + "<SavedGameSlotIconImagePath>Pack/Factions/Alliance/save-icon</SavedGameSlotIconImagePath>"
                    + "</FactionTheme></FactionThemes>"
            )
                .Records.Single();
            ContentPackEditorField field = theme.GetField(
                nameof(FactionTheme.SavedGameSlotIconImagePath)
            );

            Assert.That(ContentEditorContentSections.FactionSection(field), Is.EqualTo("Advanced"));
        }

        [Test]
        public void FactionArtworkFields_InterfaceStateImages_IncludesAndCategorizesEveryState()
        {
            ContentPackEditorCatalog themes = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID>"
                    + "<SavedGameSlotIconImagePath>Pack/Factions/Alliance/save-icon</SavedGameSlotIconImagePath>"
                    + "<GalaxyBackground><ImagePath>Pack/Factions/Alliance/galaxy</ImagePath>"
                    + "<DestroyedPlanetIconPath>Pack/Factions/Alliance/destroyed-planet</DestroyedPlanetIconPath>"
                    + "<UnexploredPlanetIconPath>Pack/Shared/Strategy/UI/Windows/PlanetSector/star-unknown</UnexploredPlanetIconPath>"
                    + "<PlanetIcons><Mixed>Pack/Factions/Alliance/asteroid-marker</Mixed></PlanetIcons>"
                    + "</GalaxyBackground>"
                    + "<TacticalHUDLayout><ImagePath>Pack/Factions/Alliance/strategy-frame</ImagePath></TacticalHUDLayout>"
                    + "<StrategyBookmarkIcons>"
                    + "<FacilityImagePath>Pack/Factions/Alliance/facility-bookmark</FacilityImagePath>"
                    + "</StrategyBookmarkIcons>"
                    + "<StrategyContextMenuTheme>"
                    + "<CheckMarkImagePath>Pack/Factions/Alliance/context-check</CheckMarkImagePath>"
                    + "</StrategyContextMenuTheme>"
                    + "<PlanetOverlayTheme>"
                    + "<GalaxyHeadquartersImagePath>Pack/Factions/Alliance/galaxy-hq</GalaxyHeadquartersImagePath>"
                    + "<UnitTileIcons>"
                    + "<FleetListIconImagePath>Pack/Factions/Alliance/fleet-list</FleetListIconImagePath>"
                    + "<MissionTileImagePath>Pack/Factions/Alliance/mission-tile</MissionTileImagePath>"
                    + "</UnitTileIcons><PlanetOverlayIcons><Missions>"
                    + "<NormalImagePath>Pack/Factions/Alliance/mission-normal</NormalImagePath>"
                    + "<HoverImagePath>Pack/Factions/Alliance/mission-hover</HoverImagePath>"
                    + "</Missions></PlanetOverlayIcons></PlanetOverlayTheme>"
                    + "<StrategyWindows><Defense><PersonnelTab>"
                    + "<ActiveImagePath>Pack/Factions/Alliance/personnel-active</ActiveImagePath>"
                    + "<InactiveImagePath>Pack/Factions/Alliance/personnel-inactive</InactiveImagePath>"
                    + "</PersonnelTab></Defense></StrategyWindows>"
                    + "</FactionTheme></FactionThemes>"
            );
            ContentPackEditorField[] fields = ContentEditorContentSections
                .FactionArtworkFields(themes.Records.Single())
                .ToArray();

            ContentPackEditorField missionHover = fields.Single(field =>
                field.Value == "Pack/Factions/Alliance/mission-hover"
            );
            ContentPackEditorField defenseInactive = fields.Single(field =>
                field.Value == "Pack/Factions/Alliance/personnel-inactive"
            );
            Assert.AreEqual(
                "Galaxy map icons",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/galaxy-hq")
                )
            );
            Assert.AreEqual(
                "Strategy view",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/galaxy")
                )
            );
            Assert.AreEqual(
                "Planet sector",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/destroyed-planet")
                )
            );
            Assert.IsFalse(
                fields.Any(field => field.Value == "Pack/Factions/Alliance/asteroid-marker"),
                "The removed mixed marker should not remain as an orphaned interface option."
            );
            ContentPackEditorField unexplored = fields.Single(field =>
                field.Value == "Pack/Shared/Strategy/UI/Windows/PlanetSector/star-unknown"
            );
            Assert.IsFalse(ContentEditorContentSections.IsFactionInterfaceField(unexplored));
            Assert.That(
                ContentEditorContentSections
                    .MapMarkerFields(unexplored.Record)
                    .Single(field => field.MemberName == unexplored.MemberName)
                    .Value,
                Is.EqualTo(unexplored.Value)
            );
            Assert.AreEqual(
                "Planet sector",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field =>
                        field.Value == "Pack/Factions/Alliance/facility-bookmark"
                    )
                )
            );
            Assert.AreEqual(
                "Strategy view",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/context-check")
                )
            );
            Assert.IsFalse(
                ContentEditorContentSections.IsFactionInterfaceField(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/save-icon")
                )
            );
            Assert.AreEqual(
                "Fleet window",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/fleet-list")
                )
            );
            Assert.AreEqual(
                "Missions",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/mission-tile")
                )
            );
            Assert.IsFalse(
                ContentEditorContentSections.IsFactionInterfaceField(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/mission-tile")
                ),
                "Serialized artwork without an interface consumer should not appear in the browser."
            );
            Assert.AreEqual(
                "Planet sector",
                ContentEditorContentSections.FactionArtworkCategory(missionHover)
            );
            Assert.AreEqual(
                "Strategy view",
                ContentEditorContentSections.FactionArtworkCategory(
                    fields.Single(field => field.Value == "Pack/Factions/Alliance/strategy-frame")
                )
            );
            Assert.AreEqual(
                "Defense window",
                ContentEditorContentSections.FactionArtworkCategory(defenseInactive)
            );
            CollectionAssert.AreEqual(
                new[] { "Missions overlay" },
                ContentEditorContentSections.FactionArtworkSections(missionHover),
                "Mission hover and normal images should share one view heading."
            );
            CollectionAssert.AreEqual(
                new[] { "Personnel tab" },
                ContentEditorContentSections.FactionArtworkSections(defenseInactive),
                "Defense tab states should share one view heading."
            );
            CollectionAssert.DoesNotContain(
                ContentEditorContentSections.FactionArtworkCategories,
                "Planet window"
            );
            CollectionAssert.DoesNotContain(
                ContentEditorContentSections.FactionArtworkCategories,
                "Galaxy"
            );
            CollectionAssert.Contains(
                ContentEditorContentSections.FactionArtworkCategories,
                "Planet sector"
            );
            CollectionAssert.DoesNotContain(
                ContentEditorContentSections.FactionArtworkCategories,
                "Other artwork"
            );
            CollectionAssert.AreEqual(
                ContentEditorContentSections.FactionArtworkCategories.OrderBy(
                    value => value,
                    StringComparer.Ordinal
                ),
                ContentEditorContentSections.FactionArtworkCategories,
                "Interface surfaces should be presented in a stable alphabetical order."
            );
            Assert.IsFalse(themes.Document.IsDirty);
        }

        [TestCase("FNTEST", false)]
        [TestCase("DEFAULT", true)]
        public void IsFactionInterfaceField_PlanetWindowTheme_ExposesOnlyManufacturingLaneArtwork(
            string faction,
            bool neutral
        )
        {
            ContentPackEditorRecord theme = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>"
                    + faction
                    + "</FactionInstanceID><PlanetWindowTheme>"
                    + "<BuildingsPane><BuildingsTabs><Production>"
                    + "<NormalImagePath>Pack/production</NormalImagePath>"
                    + "<SelectedImagePath>Pack/production-selected</SelectedImagePath>"
                    + "</Production></BuildingsTabs>"
                    + "<ConstructionHeader><ImagePath>Pack/construction-header</ImagePath></ConstructionHeader>"
                    + "<ManufacturingLaneState>"
                    + "<ActiveImagePath>Pack/lane-active</ActiveImagePath>"
                    + "<InactiveImagePath>Pack/lane-inactive</InactiveImagePath>"
                    + "</ManufacturingLaneState></BuildingsPane>"
                    + "<FleetsPane><FleetsImagePath>Pack/fleets-pane</FleetsImagePath></FleetsPane>"
                    + "<GarrisonPanel><Weapons>"
                    + "<NormalImagePath>Pack/weapons</NormalImagePath>"
                    + "<SelectedImagePath>Pack/weapons-selected</SelectedImagePath>"
                    + "</Weapons></GarrisonPanel>"
                    + "<MissionsPane><MissionTabs><PrimaryParticipants>"
                    + "<NormalImagePath>Pack/participants</NormalImagePath>"
                    + "<SelectedImagePath>Pack/participants-selected</SelectedImagePath>"
                    + "</PrimaryParticipants></MissionTabs></MissionsPane>"
                    + "</PlanetWindowTheme></FactionTheme></FactionThemes>"
            )
                .Records.Single();

            Assert.That(
                theme
                    .GetFields()
                    .Where(field =>
                        ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                    )
                    .Select(field => field.Value),
                Is.EquivalentTo(new[] { "Pack/lane-active", "Pack/lane-inactive" })
            );
        }

        [Test]
        public void FactionArtworkFields_AnimationFrameDirectory_ExcludesDirectoryFromArtwork()
        {
            ContentPackEditorCatalog themes = Catalog(
                "themes",
                "<FactionThemes><FactionTheme><FactionInstanceID>FNTEST</FactionInstanceID>"
                    + "<StrategyAdvisor><AnimationImageRoot>Pack/Frames</AnimationImageRoot>"
                    + "</StrategyAdvisor></FactionTheme></FactionThemes>"
            );
            ContentPackEditorRecord theme = themes.Records.Single();
            ContentPackEditorField animationRoot = theme
                .GetFields()
                .Single(field => field.MemberName == "AnimationImageRoot");

            Assert.IsTrue(animationRoot.IsMediaDirectory);
            Assert.IsFalse(ContentEditorContentSections.IsFactionArtworkField(animationRoot));
            Assert.AreEqual("Advanced", ContentEditorContentSections.FactionSection(animationRoot));
            Assert.IsFalse(
                ContentEditorContentSections
                    .FactionArtworkFields(theme)
                    .Any(field => field.MemberName == "AnimationImageRoot")
            );
            Assert.IsFalse(themes.Document.IsDirty);
        }

        /// <summary>
        /// Opens a fixture document as an editable catalog.
        /// </summary>
        /// <param name="name">The fixture filename.</param>
        /// <param name="xml">The catalog contents.</param>
        /// <returns>The editable fixture catalog.</returns>
        private ContentPackEditorCatalog Catalog(string name, string xml)
        {
            string path = Path.Combine(folder, name + ".xml");
            File.WriteAllText(path, xml);
            return new ContentPackEditorCatalog(
                new ContentPackEditorDocument(
                    "Pack/" + name + ".xml",
                    path,
                    path,
                    File.ReadAllText(path)
                )
            );
        }
    }
}
