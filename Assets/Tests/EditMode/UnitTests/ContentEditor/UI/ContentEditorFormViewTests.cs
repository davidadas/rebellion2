using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorFormViewTests
    {
        private string folder;
        private ContentPackEditorProject project;
        private ContentAssets assets;
        private ContentAssets fixtureAssets;
        private GameObject canvas;
        private ContentPackEditorRecord selectedRecord;
        private ContentEditorTreeNode selectedPage;
        private string section;
        private ContentEditorFormView view;

        /// <summary>
        /// Releases the textures and sprites loaded by this fixture.
        /// </summary>
        [OneTimeTearDown]
        public void ReleaseFixtureAssets()
        {
            fixtureAssets?.Dispose();
        }

        /// <summary>
        /// Creates independent document inputs without opening the editor window.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "editor-form-" + Guid.NewGuid().ToString("N")
            );
            project = ContentEditorTestData.CreateProject(folder, TestContent.Pack);
            assets = fixtureAssets ??= new ContentAssets(TestContent.Pack.FileResolver);
            section = "General";
            selectedRecord = null;
            selectedPage = null;
            canvas = new GameObject("Form test", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)canvas.transform).sizeDelta = new Vector2(800, 900);
            view = UIComponentTestHelper.InstantiatePrefabComponent<ContentEditorFormView>(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            RectTransform rect = (RectTransform)view.transform;
            rect.SetParent(canvas.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(800, 900);
            view.gameObject.SetActive(true);
            ContentBindings.Apply(view.gameObject, assets);
            view.FieldSubmitted += SubmitField;
            view.FieldValidationRequested += project.ValidateField;
            view.ClearFieldsRequested += project.ClearFields;
            view.AudioClipRemovalRequested += project.RemoveAudioClip;
            view.TraitModifierTypeRequested += SetTraitModifierType;
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Releases the isolated form and fixture-owned files.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (canvas != null)
                UnityEngine.Object.DestroyImmediate(canvas);
            if (assets != fixtureAssets)
                assets?.Dispose();
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_ShipGeneral_ShowsHullMovementAndKeepsEquipmentInComponents(string kind)
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind);
            XElement definition = ship.Element;
            definition.Elements("MaximumVelocity").Remove();
            definition.Elements("TurnTimeSeconds").Remove();
            definition.Elements("MovementCollision").Remove();
            definition.Add(
                XElement.Parse("<MaximumVelocity X='1' Y='2' Z='3' />"),
                XElement.Parse("<TurnTimeSeconds Pitch='4' Yaw='5' Roll='6' />")
            );
            definition.SetElementValue("ReverseSpeed", "7");
            definition.SetElementValue("BankingConstant", "8");
            XElement components = XElement.Parse(
                "<Components><Hardpoints><Hardpoint ComponentID='turret'/></Hardpoints>"
                    + "<ShieldGenerator ComponentID='shields'><Capacity>20</Capacity></ShieldGenerator></Components>"
            );
            definition.Elements("Components").Remove();
            definition.Add(components);

            if (kind == "CapitalShip")
            {
                components.Add(
                    XElement.Parse(
                        "<StarfighterBay><Capacity>9</Capacity><LaunchDelaySeconds>10</LaunchDelaySeconds></StarfighterBay>"
                    )
                );
                definition.Add(
                    XElement.Parse(
                        "<MovementCollision><Cylinder><Diameter>11</Diameter><Height>12</Height></Cylinder></MovementCollision>"
                    )
                );
            }

            SelectRecord(ship);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorField[] fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(control => control.Field)
                .ToArray();

            Assert.That(
                fields
                    .Where(field => field.XmlElement.AncestorsAndSelf().Contains(components))
                    .Select(field => field.Name),
                Is.Empty
            );
            Assert.That(
                fields
                    .Where(field => field.Group == "MaximumVelocity")
                    .Select(field => field.Caption),
                Is.EqualTo(new[] { "Maximum forward speed" })
            );
            Assert.That(
                fields
                    .Where(field => field.Group == "TurnTimeSeconds")
                    .Select(field => field.Caption),
                Is.EqualTo(new[] { "Full turn time (s)" })
            );
            Assert.That(
                fields
                    .Select(field => field.MemberName)
                    .Intersect(new[] { "ReverseSpeed", "BankingConstant", "LaunchDelaySeconds" }),
                Is.Empty
            );
            if (kind == "CapitalShip")
            {
                Assert.That(fields.Select(field => field.MemberName), Does.Not.Contain("Diameter"));
                Assert.That(
                    definition.Descendants("LaunchDelaySeconds").Single().Value,
                    Is.EqualTo("10")
                );
            }

            Assert.That(definition.Element("ReverseSpeed").Value, Is.EqualTo("7"));
        }

        [Test]
        public void Render_Hardpoints_ExposesEachBanksDamageRangeAndCooldown()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            XElement components = ship.Element.Element("Components");
            components.Elements("Hardpoints").Remove();
            components.Add(
                XElement.Parse(
                    "<Hardpoints><Hardpoint ComponentID='mount'>"
                        + "<ModelNodePath>Turret</ModelNodePath>"
                        + "<YawPivot><ModelNodePath>Turret/Yaw</ModelNodePath></YawPivot>"
                        + "<Muzzles><Muzzle>Turret/Yaw/Left</Muzzle></Muzzles><Banks>"
                        + "<Bank BankID='laser'><WeaponType>Turbolaser</WeaponType><Range>100</Range>"
                        + "<RandomCooldownSeconds Min='2' Max='3'/>"
                        + "<Projectile><Damage>2</Damage><Length>3</Length><Width>1</Width><ColorHex>ff0000</ColorHex>"
                        + "<DamageMultiplierByTarget><Entry><Key>Starfighter</Key><Value>2</Value></Entry></DamageMultiplierByTarget>"
                        + "</Projectile></Bank>"
                        + "<Bank BankID='ion'><WeaponType>IonCannon</WeaponType><Range>200</Range>"
                        + "<RandomCooldownSeconds Min='4' Max='5'/>"
                        + "<FiringSequence><Step><Muzzles><Muzzle>Turret/Yaw/Left</Muzzle></Muzzles></Step></FiringSequence>"
                        + "<Projectile><Damage>4</Damage></Projectile></Bank>"
                        + "</Banks></Hardpoint></Hardpoints>"
                )
            );

            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);
            OpenComponentPanel("MountPanel");
            ContentPackEditorField[] mountFields =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(control => control.Field)
                    .ToArray();
            Assert.That(
                mountFields.Any(field => field.XmlElement.Parent?.Name == "YawPivot"),
                Is.True
            );
            Assert.That(mountFields.Select(field => field.MemberName), Does.Contain("Muzzles"));
            Assert.That(
                mountFields
                    .Where(field => string.IsNullOrWhiteSpace(field.HelpText))
                    .Select(field => field.Caption),
                Is.Empty
            );
            OpenComponentPanel("BankPanel");
            ContentPackEditorField[] bankFields =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(control => control.Field)
                    .ToArray();
            Assert.That(
                bankFields
                    .Where(field => string.IsNullOrWhiteSpace(field.HelpText))
                    .Select(field => field.Caption),
                Is.Empty
            );
            Assert.That(
                bankFields.Any(field =>
                    field.XmlElement.Ancestors("DamageMultiplierByTarget").Any()
                ),
                Is.True
            );
            ContentPackEditorField multiplier = bankFields.Single(field =>
                field.XmlElement.Ancestors("DamageMultiplierByTarget").Any()
            );
            Assert.That(
                multiplier.SectionPath,
                Is.EqualTo(
                    new[]
                    {
                        "Components",
                        "Bank settings",
                        "Projectile",
                        "Damage multiplier by target",
                    }
                )
            );
            TMP_Dropdown banks = view.GetComponentsInChildren<CollectionEditorView>()
                .Single(control =>
                    control
                        .GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text == "Weapon bank")
                )
                .GetComponentInChildren<TMP_Dropdown>();

            string[] bankIDs = { "laser", "ion" };
            for (int index = 0; index < bankIDs.Length; index++)
            {
                banks.value = index;
                ContentPackEditorField[] controls =
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Select(control => control.Field)
                        .ToArray();
                ContentPackEditorField[] fields = controls
                    .Where(field =>
                        (string)
                            field.XmlElement.Ancestors("Bank").FirstOrDefault()?.Attribute("BankID")
                        == bankIDs[index]
                    )
                    .ToArray();
                Assert.That(
                    fields.Select(field => field.MemberName),
                    Is.SupersetOf(new[] { "WeaponType", "Damage", "Range", "Min", "Max" })
                );
                Assert.That(
                    controls.Select(field => field.MemberName),
                    Is.SupersetOf(new[] { "Length", "Width" })
                );
                Assert.That(
                    view.GetComponentInChildren<ContentEditorColorPickerView>().Field.MemberName,
                    Is.EqualTo("ColorHex")
                );
                Assert.That(
                    controls.Any(field => field.MemberName == "ShotsPerVolley"),
                    Is.EqualTo(index == 0)
                );
                Assert.AreEqual(
                    (index + 1) * 100,
                    (int)fields.Single(field => field.MemberName == "Range").XmlElement
                );
            }
        }

        [Test]
        public void Render_Hardpoints_ReflowKeepsProjectileControlsOnOneXmlElement()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            XElement bank = XElement.Parse(
                "<Bank BankID='main'><WeaponType>Turbolaser</WeaponType><Range>100</Range></Bank>"
            );
            ship.ShipHardpoints.ReplaceNodes(
                new XElement("Hardpoint", new XElement("Banks", bank))
            );
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);

            Assert.IsNotNull(ReadField("DeliveryMode"));
            Assert.IsNotNull(ReadField("Speed"));
            SetText("Min", "2");
            SetText("Max", "3");
            UIComponentTestHelper.InvokeLifecycle(view, "LateUpdate");
            SetText("Speed", "45");
            SetText("Damage", "11");

            XElement projectile = bank.Elements("Projectile").Single();
            Assert.That((int)projectile.Element("Speed"), Is.EqualTo(45));
            Assert.That((int)projectile.Element("Damage"), Is.EqualTo(11));

            ContentEditorFieldView ReadField(string member) =>
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field.MemberName == member);

            void SetText(string member, string value)
            {
                TMP_InputField input = ReadField(member).GetComponentInChildren<TMP_InputField>();
                input.SetTextWithoutNotify(value);
                input.onEndEdit.Invoke(value);
            }
        }

        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_ShipModel_ShowsModelSettingsAlongsideThePreview(string kind)
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind);
            ship.Element.Elements("Model").Remove();
            ship.Element.Add(
                XElement.Parse(
                    "<Model><ModelPath>Pack/ship</ModelPath><Scale>2</Scale>"
                        + "<BillboardImagePath>Pack/ship-image</BillboardImagePath><HyperspaceVariantOffset>1</HyperspaceVariantOffset>"
                        + "<DestructionEffect><ModelPath>Pack/ship-explosion</ModelPath></DestructionEffect></Model>"
                )
            );
            if (kind == "CapitalShip")
            {
                ship.Element.Elements("Bounds").Remove();
                ship.Element.Add(XElement.Parse("<Bounds><Size X='3' Y='4' Z='5'/></Bounds>"));
                ship.Element.SetElementValue("DetectionRating", "10");
            }
            else
            {
                XElement bank = ship.Element.Descendants("Bank").First();
                bank.Elements("RandomCooldownSeconds").Remove();
                bank.Add(XElement.Parse("<RandomCooldownSeconds Min='2' Max='3'/>"));
            }

            SelectRecord(ship);
            ContentPackEditorField[] general =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(control => control.Field)
                    .ToArray();
            Assert.That(general.Select(field => field.Group), Does.Not.Contain("Model"));
            Assert.That(general.Select(field => field.Group), Does.Not.Contain("Bounds"));
            if (kind == "CapitalShip")
                Assert.That(
                    general.Select(field => field.MemberName),
                    Does.Contain("DetectionRating")
                );

            RenderSection(ContentEditorContentSections.ModelSection);
            ContentPackEditorField[] fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(control => control.Field)
                .ToArray();
            Assert.That(
                fields.Select(field => field.MemberName),
                Is.SupersetOf(new[] { "Scale", "BillboardImagePath", "HyperspaceVariantOffset" })
            );
            Assert.That(
                fields.Any(field => field.XmlElement.Parent?.Name == "DestructionEffect"),
                Is.True
            );
            Assert.That(
                fields.Any(field =>
                    field.MemberName == "ModelPath" && field.XmlElement.Parent?.Name == "Model"
                ),
                Is.False
            );
            Assert.That(
                fields.Select(field => field.MemberName),
                Does.Not.Contain("DetectionRating")
            );
            if (kind == "CapitalShip")
                Assert.That(fields.Count(field => field.Group == "Bounds"), Is.EqualTo(6));
            else
            {
                RenderSection(ContentEditorContentSections.ComponentsSection);
                Assert.That(
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Select(control => control.Field)
                        .Where(field => field.XmlElement.Name == "RandomCooldownSeconds")
                        .Select(field => field.MemberName),
                    Is.SupersetOf(new[] { "Min", "Max" })
                );
            }
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        [TestCase("Building")]
        [TestCase("Planet")]
        [TestCase("EncyclopediaEntry")]
        public void Render_EncyclopediaArticle_PlacesItsImageChooserBeforeStatsAndDescription(
            string kind
        )
        {
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(item => item.Planets))
                )
                .First(item => item.Kind == kind);
            bool standalone = kind == "EncyclopediaEntry";
            string imageMember = standalone ? "ImagePath" : "EncyclopediaImagePath";
            string descriptionMember = standalone ? "Description" : "EncyclopediaDescription";
            string before = record.Catalog.Document.Text;
            ContentPackEditorField requested = null;
            view.ImportRequested += field => requested = field;

            SelectRecord(record);
            if (!standalone)
                RenderSection("Encyclopedia");
            Canvas.ForceUpdateCanvases();

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            TMP_Text[] headings = view.GetComponentsInChildren<TMP_Text>()
                .Where(text => text.fontSize == 17)
                .ToArray();
            Assert.AreEqual(1, headings.Count(text => text.text == "Article image"));
            Assert.AreEqual(1, headings.Count(text => text.text == "Description"));
            Assert.IsFalse(
                headings.Any(text => text.text.StartsWith("Encyclopedia", StringComparison.Ordinal))
            );
            Assert.IsFalse(
                headings.Any(text => text.text.StartsWith("Stat ", StringComparison.Ordinal))
            );
            ContentEditorFieldView image = fields.Single(field =>
                field.Field.MemberName == imageMember
            );
            ContentEditorFieldView description = fields.Single(field =>
                field.Field.MemberName == descriptionMember
            );
            Assert.IsFalse(
                image
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Single(text => text.name == "SelectedMedia")
                    .gameObject.activeSelf
            );
            RectTransform imageRect = (RectTransform)image.transform;
            RectTransform descriptionRect = (RectTransform)description.transform;
            Assert.GreaterOrEqual(
                imageRect.anchoredPosition.y - imageRect.rect.height,
                descriptionRect.anchoredPosition.y
            );
            foreach (
                ContentEditorFieldView stat in fields.Where(field =>
                    field.Field.Group is "Stats" or "EncyclopediaStats"
                )
            )
            {
                RectTransform statRect = (RectTransform)stat.transform;
                Assert.GreaterOrEqual(
                    imageRect.anchoredPosition.y - imageRect.rect.height,
                    statRect.anchoredPosition.y
                );
                Assert.GreaterOrEqual(
                    statRect.anchoredPosition.y - statRect.rect.height,
                    descriptionRect.anchoredPosition.y
                );
            }
            Button import = image
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "Import");
            string caption = import.GetComponentInChildren<TMP_Text>().text;
            Assert.IsTrue(
                caption.Contains("image", StringComparison.Ordinal)
                    || caption.Contains("portrait", StringComparison.Ordinal),
                caption
            );
            import.onClick.Invoke();
            Assert.AreSame(image.Field, requested);
            Assert.AreEqual(before, record.Catalog.Document.Text);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("Ship lore", "EncyclopediaDescription", "Ship lore")]
        [TestCase("", "Description", "Older ship article")]
        public void Render_CapitalShip_ShowsOnlyTheDescriptionUsedInTheEncyclopedia(
            string lore,
            string member,
            string expectedText
        )
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            ship.Element.SetElementValue("Description", "Older ship article");
            ship.Element.SetElementValue("EncyclopediaDescription", lore);

            SelectRecord(ship);
            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(row => row.Field.Group is "Description" or "EncyclopediaDescription")
            );

            RenderSection("Encyclopedia");
            ContentEditorFieldView description =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(row => row.Field.Group is "Description" or "EncyclopediaDescription");
            Assert.AreEqual(member, description.Field.MemberName);
            Assert.AreEqual(expectedText, description.Field.Value);
            Assert.IsFalse(ship.Catalog.Document.IsDirty);
        }

        [TestCase("Planet", 420)]
        [TestCase("Planet", 1000)]
        [TestCase("CapitalShip", 420)]
        [TestCase("CapitalShip", 1000)]
        public void Render_EncyclopediaStats_UsesAlignedEditableRowsAndRetainsUndo(
            string kind,
            int width
        )
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(item => item.Planets))
                )
                .First(item => item.Kind == kind);
            SelectRecord(record);
            RenderSection("Encyclopedia");
            Canvas.ForceUpdateCanvases();

            ContentEditorFieldView[] fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Where(field => field.Field.Group == "EncyclopediaStats")
                .ToArray();
            Assert.IsTrue(fields.Length > 0);
            foreach (var row in fields.GroupBy(field => field.Field.Container))
            {
                ContentEditorFieldView label = row.Single(field =>
                    field.Field.MemberName == "Label"
                );
                ContentEditorFieldView value = row.Single(field =>
                    field.Field.MemberName == "Value"
                );
                RectTransform labelRect = (RectTransform)label.transform;
                RectTransform valueRect = (RectTransform)value.transform;
                Assert.AreEqual(labelRect.anchoredPosition.y, valueRect.anchoredPosition.y);
                Assert.LessOrEqual(
                    labelRect.anchoredPosition.x + labelRect.rect.width,
                    valueRect.anchoredPosition.x
                );
            }
            TMP_Text[] headings = view.GetComponentsInChildren<TMP_Text>()
                .Where(text => text.fontSize == 17)
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { "Article image", "Stats", "Description" },
                headings
                    .OrderByDescending(text => ((RectTransform)text.transform).anchoredPosition.y)
                    .Select(text => text.text)
            );
            ContentEditorFieldView edited = fields.First(field =>
                field.Field.MemberName == "Value"
            );
            string before = edited.Field.Value;
            TMP_InputField input = edited.GetComponentInChildren<TMP_InputField>();
            input.SetTextWithoutNotify("Updated stat");
            input.onEndEdit.Invoke(input.text);
            Assert.AreEqual("Updated stat", edited.Field.Value);
            Assert.IsTrue(project.Undo());
            RenderForm();
            Assert.AreEqual(
                before,
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .First(field =>
                        field.Field.Group == "EncyclopediaStats"
                        && field.Field.MemberName == "Value"
                    )
                    .Field.Value
            );
        }

        [TestCase(300)]
        [TestCase(420)]
        [TestCase(1000)]
        public void Render_EmptyStandaloneArticle_KeepsItsImageChooserAvailableWithoutChangingTheFile(
            int width
        )
        {
            ContentPackEditorRecord article = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "EncyclopediaEntry");
            XDocument xml = XDocument.Parse(article.Catalog.Document.Text);
            XElement entry = xml
                .Root.Elements()
                .Single(element => element.Element("TypeID")?.Value == article.ID);
            entry.Element("ImagePath")?.Remove();
            entry.Element("Description")?.Remove();
            project.SetDocumentText(article.Catalog.Document, xml.ToString());
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            string before = article.Catalog.Document.Text;

            SelectRecord(article);

            ContentEditorFieldView image = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "ImagePath");
            Assert.AreEqual(
                "Choose image...",
                image
                    .GetComponentsInChildren<Button>()
                    .Single(button => button.name == "Import")
                    .GetComponentInChildren<TMP_Text>()
                    .text
            );
            Assert.IsNotNull(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field.MemberName == "Description")
            );
            ContentEditorFieldView identity = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "TypeID");
            Assert.IsTrue(identity.transform.Find("Label").gameObject.activeSelf);
            Assert.AreEqual(before, article.Catalog.Document.Text);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_FactionArticleWithoutImage_PlacesAChooserBeforeItsDescription(
            bool mission
        )
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = mission
                ? navigation.Find("missions/Diplomacy")
                : navigation.Find("factions/Alliance");
            ContentPackEditorRecord article = mission
                ? page
                    .MissionPresentations.Single(scope => scope.Caption == "Alliance")
                    .Fields.First(field => field.Record.Kind == "EncyclopediaEntry")
                    .Record
                : page.RelatedRecords.Single(record =>
                    record.Kind == "EncyclopediaEntry" && record.ID == "FLEET"
                );
            XDocument xml = XDocument.Parse(article.Catalog.Document.Text);
            xml.Root.Elements()
                .Single(element => element.Element("TypeID")?.Value == article.ID)
                .Element("ImagePath")
                ?.Remove();
            project.SetDocumentText(article.Catalog.Document, xml.ToString());
            string before = article.Catalog.Document.Text;
            ContentPackEditorField requested = null;
            view.ImportRequested += field => requested = field;

            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(page.Key));
            if (mission)
            {
                TMP_Dropdown selector = view
                    .transform.parent.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(control => control.name == "PresentationScopeDropdown");
                selector.value = selector.options.FindIndex(option => option.text == "Alliance");
            }
            else
                RenderSection("Encyclopedia");

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            ContentEditorFieldView image = fields.Single(field =>
                field.Field.MemberName == "ImagePath"
            );
            ContentEditorFieldView description = fields.Single(field =>
                field.Field.MemberName == "Description"
            );
            if (mission)
                Assert.Greater(
                    ((RectTransform)image.transform).anchoredPosition.x,
                    ((RectTransform)description.transform).anchoredPosition.x
                );
            else
                Assert.GreaterOrEqual(
                    ((RectTransform)image.transform).anchoredPosition.y
                        - ((RectTransform)image.transform).rect.height,
                    ((RectTransform)description.transform).anchoredPosition.y
                );
            Assert.IsFalse(
                fields.Any(field =>
                    field.Field.Record.Kind == "EncyclopediaEntry"
                    && field.Field.MemberName == "TypeID"
                )
            );
            image
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "Import")
                .onClick.Invoke();
            Assert.AreEqual(article.ID, requested.Record.ID);
            Assert.AreEqual("ImagePath", requested.MemberName);
            Assert.AreEqual(before, article.Catalog.Document.Text);
        }

        [TestCase("PlanetIconPath")]
        [TestCase("EncyclopediaImagePath")]
        public void Render_PlanetArtworkChoice_ChangesOnlyTheSelectedPlanetWithoutCopyingImages(
            string member
        )
        {
            ContentPackEditorRecord[] planets = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .Take(2)
                .ToArray();
            ContentPackEditorField source = planets[0].GetField(member);
            string original = source.Value;
            string other = planets[1].GetField(member).Value;
            string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
            SelectRecord(planets[0]);
            if (member == "EncyclopediaImagePath")
                RenderSection("Encyclopedia");
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == member);
            var options = ContentEditorPlanetArtwork.GetChoices(project, source).Keys.ToArray();
            string selected = options.First(address => address.Length > 0 && address != original);
            TMP_Dropdown dropdown = field.GetComponentInChildren<TMP_Dropdown>();
            Assert.IsTrue(dropdown.options.Any(option => option.image != null));
            Assert.IsNotNull(dropdown.captionImage.sprite);

            dropdown.value = Array.IndexOf(options, selected);

            Assert.AreEqual(selected, source.Value);
            Assert.AreEqual(other, planets[1].GetField(member).Value);
            CollectionAssert.AreEquivalent(
                files,
                Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            );
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                original,
                project
                    .GetCatalogs()
                    .Where(catalog => catalog.IsMap)
                    .SelectMany(catalog => catalog.Records)
                    .SelectMany(record => record.Planets)
                    .First()
                    .GetField(member)
                    .Value
            );
        }

        [Test]
        public void Render_PlanetGeneral_ShowsMapAndCombatImageSelectorsBesideMapProperties()
        {
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .First();

            planet.Element.SetElementValue(
                "SpaceCombatImagePath",
                "Pack/Shared/Planets/tactical-background-blue-brown-continental"
            );
            SelectRecord(planet);

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.IsTrue(fields.Any(field => field.Field.MemberName == "SpaceCombatImagePath"));
            Assert.IsFalse(fields.Any(field => field.Field.MemberName == "EncyclopediaImagePath"));
            Assert.IsTrue(fields.Any(field => field.Field.MemberName == "PositionX"));
            Assert.IsTrue(
                fields
                    .Single(field => field.Field.MemberName == "PlanetIconPath")
                    .GetComponentInChildren<TMP_Dropdown>()
                    .options.Any(option => option.image != null)
            );
            RenderSection("Encyclopedia");
            fields = view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.IsTrue(fields.Any(field => field.Field.MemberName == "EncyclopediaImagePath"));
            Assert.IsFalse(fields.Any(field => field.Field.MemberName == "PlanetIconPath"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_PlanetImageSelectionChanged_RefreshesSharedReplacementAvailability(
            bool selectImage
        )
        {
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .First();
            ContentPackEditorField source = planet.GetField("PlanetIconPath");
            if (selectImage)
                project.SetField(source, string.Empty);
            SelectRecord(planet);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "PlanetIconPath");
            string[] choices = ContentEditorPlanetArtwork
                .GetChoices(project, field.Field)
                .Keys.ToArray();
            string selected = selectImage
                ? choices.First(address => address.Length > 0)
                : string.Empty;

            field.GetComponentInChildren<TMP_Dropdown>().value = Array.IndexOf(choices, selected);
            view.Render(project, assets, selectedRecord, null, "General", false);

            Button replace = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "PlanetIconPath")
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>()?.text == "Replace shared image..."
                );
            Assert.AreEqual(selectImage, replace.interactable);
        }

        [Test]
        public void Render_PlanetArtworkActions_SeparatesAddingFromReplacingSharedImages()
        {
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .First();
            ContentPackEditorField added = null;
            ContentPackEditorField replaced = null;
            view.ImportRequested += field => added = field;
            view.MediaReplacementRequested += field => replaced = field;
            SelectRecord(planet);
            ContentEditorFieldView image = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "PlanetIconPath");
            string original = image.Field.Value;
            Button add = image
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>()?.text == "Add image..."
                );
            Button replace = image
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>()?.text == "Replace shared image..."
                );

            add.onClick.Invoke();
            Assert.AreSame(image.Field, added);
            Assert.IsNull(replaced);
            Assert.IsTrue(replace.interactable);
            replace.onClick.Invoke();

            Assert.AreSame(image.Field, replaced);
            Assert.AreEqual(original, image.Field.Value);
        }

        [TestCase(260)]
        [TestCase(800)]
        [TestCase(1200)]
        public void SetLayout_PlanetArtworkSelector_KeepsChoicesAndActionsInsideTheRowWithoutOverlaps(
            int width
        )
        {
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .First();
            SelectRecord(planet);
            ContentEditorFieldView image = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "PlanetIconPath");

            int height = image.SetLayout(new Rect(0, 0, width, 0), width < 600 ? 0 : 128);
            Canvas.ForceUpdateCanvases();

            RectTransform root = (RectTransform)image.transform;
            RectInt[] controls = image
                .GetComponentsInChildren<Button>()
                .Select(button => UILayout.GetSourceRect((RectTransform)button.transform, root))
                .Append(
                    UILayout.GetSourceRect(
                        (RectTransform)image.GetComponentInChildren<TMP_Dropdown>().transform,
                        root
                    )
                )
                .ToArray();
            foreach (RectInt control in controls)
            {
                Assert.GreaterOrEqual(control.x, 0);
                Assert.LessOrEqual(control.xMax, width);
                Assert.LessOrEqual(control.yMax, height);
            }
            for (int index = 0; index < controls.Length; index++)
                foreach (RectInt other in controls.Skip(index + 1))
                    Assert.IsFalse(controls[index].Overlaps(other));
        }

        [Test]
        public void Render_PlanetSectorWindow_ShowsTheSectorHeaderButtons()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.PlanetSectorWindowPageKey));

            ContentEditorSectorPreview preview =
                view.GetComponentInChildren<ContentEditorSectorPreview>();
            RawImagePressVisual[] controls = preview.GetWindowControls().ToArray();
            CollectionAssert.AreEquivalent(
                new[] { "SwapButtonImage", "CloseButtonImage" },
                controls.Select(control => control.name)
            );
            Assert.IsTrue(
                controls.All(control =>
                    control.isActiveAndEnabled && control.PressedTexture != null
                )
            );
        }

        [Test]
        public void Render_PlanetSectorWindow_ListsSharedElementsAndColorSwatch()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.PlanetSectorWindowPageKey));

            TMP_Dropdown elements = GetInterfaceElementPicker();
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    "Swap (shared)",
                    "Close (shared)",
                    "Background image (shared)",
                    "Background color (shared)",
                },
                elements.options.Select(option => option.text)
            );
            Assert.IsNotNull(
                elements.options.Single(option => option.text == "Background color (shared)").image
            );
        }

        [Test]
        public void Render_PlanetSectorBackgroundColor_UpdatesTheRenderedWindow()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.PlanetSectorWindowPageKey));
            ContentEditorSectorPreview preview =
                view.GetComponentInChildren<ContentEditorSectorPreview>();
            RawImage background = preview
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "DimPanelImage");
            Color original = background.color;
            ChooseInterfaceElement("Background color (shared)");
            ContentEditorColorPickerView picker =
                view.GetComponentInChildren<ContentEditorColorPickerView>();

            picker.GetComponentInChildren<TMP_InputField>().onEndEdit.Invoke("123456");

            Assert.AreEqual("123456", picker.Field.Value);
            Assert.AreEqual(
                new Color32(18, 52, 86, ((Color32)original).a),
                (Color32)background.color
            );
        }

        [Test]
        public void Render_PlanetSectorSwapButtonDragged_CommitsItsPlacement()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(
                ContentEditorContentSections.PlanetSectorWindowPageKey
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            SelectPage(page);
            Canvas.ForceUpdateCanvases();
            ContentEditorSectorPreview preview =
                view.GetComponentInChildren<ContentEditorSectorPreview>();
            RawImagePressVisual swap = preview
                .GetWindowControls()
                .Single(control => control.name == "SwapButtonImage");
            RectTransform rect = (RectTransform)swap.transform;
            Vector2 origin = rect.anchoredPosition;
            Vector2 start = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
            Vector2 end = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.parent.TransformPoint(
                    rect.parent.InverseTransformPoint(rect.TransformPoint(rect.rect.center))
                        + new Vector3(-20, -10, 0)
                )
            );
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = swap.gameObject,
                pressPosition = start,
                position = start,
            };
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.pointerMoveHandler);
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = end;
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.endDragHandler);

            SelectPage(page);
            Assert.AreEqual(origin + new Vector2(-20, -10), rect.anchoredPosition);
        }

        [Test]
        public void Render_PlanetWindowHeader_ShowsEditableButtonArtwork()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.PlanetWindowHeaderPageKey));

            PlanetWindowHeader header = view.GetComponentInChildren<PlanetWindowHeader>();
            CollectionAssert.AreEquivalent(
                new[]
                {
                    ContentEditorArtworkWindowPreview.PlanetHeaderWindowName,
                    "TitleImage",
                    "OpenSectorButtonImage",
                    "MinimizeButtonImage",
                    "CloseButtonImage",
                },
                header.GetComponentsInChildren<RawImage>().Select(image => image.name)
            );
            Assert.IsTrue(header.Title.GetComponent<ContentEditorArtworkEditTarget>().CanMove);
            Assert.IsTrue(header.Caption.GetComponent<ContentEditorArtworkEditTarget>().CanMove);
            foreach (
                RawImagePressVisual button in new[]
                {
                    header.OpenSector,
                    header.Minimize,
                    header.Close,
                }
            )
            {
                Assert.IsNotNull(button.ReleasedTexture);
                Assert.IsNotNull(button.PressedTexture);
                Assert.IsTrue(button.GetComponent<ContentEditorArtworkEditTarget>().CanMove);
            }
            foreach (string button in new[] { "Open sector", "Minimize", "Close" })
            {
                ChooseInterfaceElement(button + " (shared)");
                var fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(row => row.Field.MediaType == ContentPackEditorMediaType.Image)
                    .Select(row => row.Field.MemberName)
                    .ToArray();
                Assert.That(fields, Has.Length.EqualTo(2));
                Assert.That(
                    fields.Any(member =>
                        member.EndsWith("PressedImagePath", StringComparison.Ordinal)
                    ),
                    Is.True
                );
            }
        }

        [Test]
        public void Render_PlanetWindowHeaderAfterAssetReload_UsesTheReplacementTextures()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(
                ContentEditorContentSections.PlanetWindowHeaderPageKey
            );
            using ContentAssets original = ContentPackEditorStorage.CreateAssets(project);
            using ContentAssets replacement = ContentPackEditorStorage.CreateAssets(project);
            ContentBindings.Apply(view.gameObject, original);
            assets = original;
            SelectPage(page);
            RawImagePressVisual close = view.GetComponentInChildren<PlanetWindowHeader>().Close;
            Texture oldTexture = close.ReleasedTexture;
            Assert.IsTrue(oldTexture != null);

            ContentBindings.Apply(view.gameObject, replacement);
            assets = replacement;
            SelectPage(page);
            original.Dispose();
            Assert.IsTrue(oldTexture == null);
            SelectPage(page);

            ContentPressVisualBinding binding = close.GetComponent<ContentPressVisualBinding>();
            Assert.AreSame(replacement.GetTexture(binding.UpAddress), close.ReleasedTexture);
            Assert.AreSame(replacement.GetTexture(binding.DownAddress), close.PressedTexture);
        }

        [Test]
        public void Render_PlanetWindowHeaderNudged_KeepsButtonPositionThroughRebind()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(
                ContentEditorContentSections.PlanetWindowHeaderPageKey
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            SelectPage(page);
            RawImagePressVisual close = view.GetComponentInChildren<PlanetWindowHeader>().Close;
            RectTransform rect = (RectTransform)close.transform;
            Vector2 start = rect.anchoredPosition;

            Assert.IsTrue(
                close.GetComponent<ContentEditorArtworkEditTarget>().Nudge(new Vector2Int(-4, 2))
            );
            SelectPage(page);

            Assert.AreEqual(start + new Vector2(-4, -2), rect.anchoredPosition);
        }

        [Test]
        public void Render_ConfirmationWindow_ShowsTheSharedDialog()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            ConfirmationDialogView dialog = view.GetComponentInChildren<ConfirmationDialogView>();

            Assert.IsNotNull(dialog);
            CollectionAssert.AreEquivalent(
                new[] { "ConfirmButtonImage", "CancelButtonImage" },
                dialog
                    .GetComponentsInChildren<RawImagePressVisual>()
                    .Select(control => control.name)
            );
        }

        [Test]
        public void Render_StrategyConfirmation_OffersButtonArtworkInTheSharedPicker()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");

            panels.value = panels.options.FindIndex(option => option.text == "Strategy command");
            ChooseInterfaceElement("OK");

            Assert.That(view.GetComponentInChildren<ConfirmDialogWindowView>(), Is.Not.Null);
            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(row => row.Field.IsMedia)
                    .Select(row => row.Field.Caption),
                Is.EquivalentTo(new[] { "Normal image", "Pressed image" })
            );
        }

        [Test]
        public void Render_StrategyConfirmationWithRenamedFrame_UsesPrefabReferences()
        {
            var preview = view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                .First(surface => surface.transform.Find("ConfirmDialogWindow") != null);
            Transform dialog = preview.transform.Find("ConfirmDialogWindow");
            RawImage background = dialog.Find("BackgroundImage").GetComponent<RawImage>();
            Texture original = background.texture;
            background.name = "Renamed frame";
            var navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");

            panels.value = panels.options.FindIndex(option => option.text == "Strategy command");

            Assert.That(dialog.gameObject.activeInHierarchy, Is.True);
            Assert.That(background.texture, Is.SameAs(original));
        }

        [Test]
        public void Render_ConfirmationWindow_FramesOnlyTheDialogArtwork()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            ConfirmationDialogView dialog = view.GetComponentInChildren<ConfirmationDialogView>();
            RectTransform root = (RectTransform)dialog.transform;

            Assert.IsFalse(root.Find("InputBlocker").gameObject.activeSelf);
            RectInt bounds = UILayout.GetSourceRect(dialog.BackgroundArtwork.rectTransform, root);
            Assert.AreEqual(new RectInt(0, 0, (int)root.rect.width, (int)root.rect.height), bounds);
        }

        [TestCase(ContentEditorContentSections.PlanetWindowHeaderPageKey)]
        [TestCase(ContentEditorContentSections.ConfirmationWindowPageKey)]
        public void Render_SharedWindowArtworkOnly_ShowsSharedArtworkHint(string pageKey)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(pageKey));
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            int artwork = panels.options.FindIndex(option => option.text == "Artwork only");
            Assert.That(artwork, Is.GreaterThanOrEqualTo(0));

            panels.value = artwork;

            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(text => text.text == "Select an element to edit shared artwork."),
                Is.True
            );
        }

        [Test]
        public void Render_ConfirmationArtworkOnly_UsesBuiltInBackground()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            ChooseInterfaceElement("Background image (shared)");
            Texture builtIn =
                view.GetComponentInChildren<ConfirmationDialogView>().BackgroundArtwork.texture;
            Assert.That(builtIn, Is.Not.Null);
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            int artwork = panels.options.FindIndex(option => option.text == "Artwork only");
            Assert.That(artwork, Is.GreaterThanOrEqualTo(0));

            panels.value = artwork;

            RawImage preview = view
                .transform.Find("InterfaceWorkspace/Canvas/ArtworkSlot/Artwork")
                .GetComponent<RawImage>();
            Assert.That(preview.enabled, Is.True);
            Assert.That(preview.texture, Is.SameAs(builtIn));
        }

        [Test]
        public void Render_ConfirmationWindow_ExposesEditableArtworkStates()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            List<string> fields = new();
            foreach (
                string element in new[]
                {
                    "Background image (shared)",
                    "Yes (shared)",
                    "No (shared)",
                }
            )
            {
                ChooseInterfaceElement(element);
                fields.AddRange(
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Where(row => row.Field.MediaType == ContentPackEditorMediaType.Image)
                        .Select(row => row.Field.MemberName)
                );
            }
            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(ConfirmationWindowArtwork.BackgroundImagePath),
                    nameof(ConfirmationWindowArtwork.YesImagePath),
                    nameof(ConfirmationWindowArtwork.YesPressedImagePath),
                    nameof(ConfirmationWindowArtwork.NoImagePath),
                    nameof(ConfirmationWindowArtwork.NoPressedImagePath),
                },
                fields
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_ConfirmationMessageAreaDragged_CommitsTheEditedRectangle(bool resize)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(
                ContentEditorContentSections.ConfirmationWindowPageKey
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            SelectPage(page);
            ChooseInterfaceElement("Message text area (shared)");
            Canvas.ForceUpdateCanvases();
            RectTransform message =
                view.GetComponentInChildren<ConfirmationDialogView>().MessageAreaTransform;
            RectTransform region = (RectTransform)
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(target => target.name == "InterfaceRegion-ConfirmationMessageArea")
                    .transform;
            ExecuteEvents.Execute(
                region.gameObject,
                new PointerEventData(null),
                ExecuteEvents.pointerEnterHandler
            );
            RectInt expected = UILayout.GetSourceRect(message);
            Vector2 grab = resize
                ? new Vector2(region.rect.xMax - 2, region.rect.yMin + 2)
                : region.rect.center;
            Vector3 worldPoint = region.TransformPoint(grab);
            Vector2 end = RectTransformUtility.WorldToScreenPoint(
                null,
                message.parent.TransformPoint(
                    message.parent.InverseTransformPoint(worldPoint) + new Vector3(20, -10, 0)
                )
            );
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, worldPoint);
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = region.gameObject,
                pressPosition = start,
                position = start,
            };
            ExecuteEvents.Execute(region.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = end;
            ExecuteEvents.Execute(region.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(region.gameObject, drag, ExecuteEvents.endDragHandler);

            if (resize)
                expected.size += new Vector2Int(20, 10);
            else
                expected.position += new Vector2Int(20, 10);
            XElement area = selectedRecord.Element.Element(
                nameof(ContentPackDefinition.ConfirmationMessageArea)
            );
            Assert.IsNotNull(area);
            SelectPage(page);
            Assert.AreEqual(expected, UILayout.GetSourceRect(message));
        }

        [Test]
        public void Render_ConfirmationButtonNudged_KeepsSelectionThroughRebind()
        {
            EventSystem previous = EventSystem.current;
            GameObject eventObject = new("Preview events", typeof(EventSystem));
            EventSystem events = eventObject.GetComponent<EventSystem>();
            UIComponentTestHelper.InvokeLifecycle(events, "OnEnable");
            EventSystem.current = events;
            try
            {
                ContentEditorNavigation navigation = new();
                navigation.Render(project.GetCatalogs());
                ContentEditorTreeNode page = navigation.Find(
                    ContentEditorContentSections.ConfirmationWindowPageKey
                );
                view.ArtworkPlacementSubmitted += changes =>
                {
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
                    SelectPage(page);
                };
                SelectPage(page);
                GameObject button =
                    view.GetComponentInChildren<ConfirmationDialogView>().NoArtwork.gameObject;
                RectTransform rect = (RectTransform)button.transform;
                Vector2 origin = rect.anchoredPosition;
                Canvas.ForceUpdateCanvases();
                Vector2 point = RectTransformUtility.WorldToScreenPoint(
                    null,
                    rect.TransformPoint(rect.rect.center)
                );
                PointerEventData click = new(events)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 1,
                    position = point,
                    pressPosition = point,
                };
                ExecuteEvents.Execute(button, click, ExecuteEvents.pointerClickHandler);
                Assert.AreSame(button, events.currentSelectedGameObject);

                Assert.IsTrue(
                    button.GetComponent<ContentEditorArtworkEditTarget>().Nudge(Vector2Int.right)
                );
                Assert.IsTrue(
                    button.GetComponent<ContentEditorArtworkEditTarget>().Nudge(Vector2Int.right)
                );

                Assert.AreSame(button, events.currentSelectedGameObject);
                Assert.AreEqual(origin + Vector2.right * 2, rect.anchoredPosition);
                Assert.IsTrue(rect.Find("ContentEditorArtworkHoverFrame").gameObject.activeSelf);
            }
            finally
            {
                UIComponentTestHelper.InvokeLifecycle(events, "OnDisable");
                UnityEngine.Object.DestroyImmediate(eventObject);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void Render_ConfirmationButtonDragged_SuppressesHoverOnOtherArtworkUntilRelease()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey));
            Canvas.ForceUpdateCanvases();
            ConfirmationDialogView dialog = view.GetComponentInChildren<ConfirmationDialogView>();
            RectTransform yes = (RectTransform)dialog.YesArtwork.transform;
            GameObject no = dialog.NoArtwork.gameObject;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(
                null,
                yes.TransformPoint(yes.rect.center)
            );
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = yes.gameObject,
                pressPosition = point,
                position = point,
            };
            RectTransform noRect = (RectTransform)no.transform;
            PointerEventData hover = new(null)
            {
                pointerEnter = no,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    noRect.TransformPoint(noRect.rect.center)
                ),
            };
            GameObject otherOutline = no
                .transform.Find("ContentEditorArtworkHoverFrame")
                .gameObject;

            ExecuteEvents.Execute(yes.gameObject, drag, ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(no, hover, ExecuteEvents.pointerEnterHandler);
            Assert.IsFalse(otherOutline.activeSelf);

            ExecuteEvents.Execute(yes.gameObject, drag, ExecuteEvents.endDragHandler);
            ExecuteEvents.Execute(no, hover, ExecuteEvents.pointerEnterHandler);
            Assert.IsTrue(otherOutline.activeSelf);
        }

        [Test]
        public void Render_StrategyAdvisorPlacement_OmitsCoordinateInputs()
        {
            RenderStrategyAdvisorPreview();

            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field => ContentEditorContentSections.IsAdvisorPlacementField(field.Field))
            );
        }

        [TestCase("ProtocolImage", nameof(StrategyAdvisorTheme.ProtocolSourceLayout))]
        [TestCase("DroidImage", nameof(StrategyAdvisorTheme.DroidSourceLayout))]
        public void Render_StrategyAdvisorPortraitDragged_SubmitsItsCoordinates(
            string portraitName,
            string layoutName
        )
        {
            RenderStrategyAdvisorPreview();
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            RectTransform portrait = preview
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == portraitName)
                .rectTransform;
            RectInt origin = UILayout.GetSourceRect(portrait);
            Vector3 center = portrait.TransformPoint(portrait.rect.center);
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, center);
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = portrait.gameObject,
                pressPosition = start,
                position = start,
            };
            IReadOnlyList<ContentEditorArtworkPlacementChange> committed = null;
            view.ArtworkPlacementSubmitted += changes => committed = changes;

            ExecuteEvents.Execute(portrait.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = RectTransformUtility.WorldToScreenPoint(
                null,
                center + portrait.TransformVector(new Vector3(8, -6, 0))
            );
            ExecuteEvents.Execute(portrait.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(portrait.gameObject, drag, ExecuteEvents.endDragHandler);

            Assert.IsNotNull(committed);
            Assert.IsTrue(
                committed.All(change => change.Field.XmlElement.Parent.Name == layoutName)
            );
            CollectionAssert.AreEquivalent(
                new[]
                {
                    (nameof(SourceRectLayout.X), origin.x + 8),
                    (nameof(SourceRectLayout.Y), origin.y + 6),
                },
                committed.Select(change => (change.Field.MemberName, change.Value))
            );
        }

        [TestCase("TickTextField", nameof(TacticalHUDLayout.TickCounterSourceLayout))]
        [TestCase("RawMaterialsTextField", nameof(TacticalHUDLayout.RawMaterialsSourceLayout))]
        [TestCase(
            "RefinedMaterialsTextField",
            nameof(TacticalHUDLayout.RefinedMaterialsSourceLayout)
        )]
        [TestCase("MaintenanceTextField", nameof(TacticalHUDLayout.MaintenanceSourceLayout))]
        [TestCase("TickTextField", nameof(TacticalHUDLayout.TickCounterSourceLayout), false)]
        public void Render_StrategyHudCounterDragged_CommitsItsSourceLayout(
            string controlName,
            string memberName,
            bool hasLayout = true
        )
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "hud-layout"),
                "hud-layout-test",
                "HUD layout test",
                "1.0.0"
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/Alliance");
            ContentPackEditorRecord theme = page.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            XElement hud = theme.Element.Element(nameof(FactionTheme.TacticalHUDLayout));
            if (!hasLayout)
                hud.Element(memberName).Remove();
            IReadOnlyList<ContentEditorArtworkPlacementChange> committed = null;
            view.ArtworkPlacementSubmitted += changes =>
            {
                committed = changes;
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            SelectPage(page);
            RenderSection("Interfaces");
            SelectArtworkSurface("Strategy view");
            Canvas.ForceUpdateCanvases();
            TextMeshProUGUI counter = view.GetComponentsInChildren<TextMeshProUGUI>()
                .Single(text => text.name == controlName);
            ContentEditorArtworkEditTarget target =
                counter.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsNotNull(target, controlName);
            Assert.IsTrue(target.CanMove, controlName);
            Vector2 origin = counter.rectTransform.anchoredPosition;
            RectInt bounds = UILayout.GetSourceRect(counter.rectTransform);
            RectTransform root =
                counter
                    .GetComponentInParent<ContentEditorArtworkWindowPreview>()
                    .transform.Find("StrategyView") as RectTransform;
            Vector3 center = counter.rectTransform.TransformPoint(counter.textBounds.center);
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, center);
            Vector2 end = RectTransformUtility.WorldToScreenPoint(
                null,
                center + root.TransformVector(new Vector3(8, -6, 0))
            );
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = counter.gameObject,
                pressPosition = start,
                position = start,
            };
            Assert.IsTrue(
                ExecuteEvents.Execute(counter.gameObject, drag, ExecuteEvents.beginDragHandler)
            );
            Assert.IsTrue(drag.used, "The preview must accept the counter drag.");
            drag.position = end;
            ExecuteEvents.Execute(counter.gameObject, drag, ExecuteEvents.dragHandler);
            Assert.AreEqual(origin + new Vector2(8, -6), counter.rectTransform.anchoredPosition);
            ExecuteEvents.Execute(counter.gameObject, drag, ExecuteEvents.endDragHandler);
            Assert.IsNotNull(committed, "Releasing the counter must submit a placement.");

            XElement layout = hud.Element(memberName);
            Assert.IsNotNull(layout);
            Assert.AreEqual(bounds.x + 8, (int)layout.Element(nameof(SourceRectLayout.X)));
            Assert.AreEqual(bounds.y + 6, (int)layout.Element(nameof(SourceRectLayout.Y)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_StrategyHudSpeedBarDragged_UsesTheArtworkAtThePressPosition(
            bool useGrabArea
        )
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "speed-bar"),
                "speed-bar-test",
                "Speed bar test",
                "1.0.0"
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Strategy view");
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            RectTransform tick = preview
                .GetComponentsInChildren<TextMeshProUGUI>()
                .Single(text => text.name == "TickTextField")
                .rectTransform;
            RectTransform speed = preview
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "SpeedIndicatorImage")
                .rectTransform;
            RectTransform speedGrab = preview
                .GetComponentsInChildren<UIRaycastArea>()
                .Single(hit => hit.name == "GameSpeedButton")
                .GetComponent<RectTransform>();
            Vector2 tickOrigin = tick.anchoredPosition;
            Vector2 speedOrigin = speed.anchoredPosition;
            Vector3 point = useGrabArea
                ? speedGrab.TransformPoint(
                    new Vector2(speedGrab.rect.xMax - 1, speedGrab.rect.center.y)
                )
                : speed.TransformPoint(speed.rect.center);
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, point);
            Assert.IsFalse(
                tick.GetComponent<ContentEditorArtworkEditTarget>().ContainsScreenPoint(start, null)
            );
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = tick.gameObject,
                position = start,
                pressPosition = start,
            };

            ExecuteEvents.Execute(tick.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = RectTransformUtility.WorldToScreenPoint(
                null,
                point + speed.TransformVector(new Vector3(8, -6, 0))
            );
            ExecuteEvents.Execute(tick.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(tick.gameObject, drag, ExecuteEvents.endDragHandler);

            Assert.AreEqual(tickOrigin, tick.anchoredPosition);
            Assert.AreEqual(speedOrigin + new Vector2(8, -6), speed.anchoredPosition);
        }

        [Test]
        public void Render_StrategyHudSpeedHitArea_RoutesClicksToAuthoringPreview()
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "speed-area"),
                "speed-area-test",
                "Speed area test",
                "1.0.0"
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Strategy view");
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            UIRaycastArea hit = preview
                .GetComponentsInChildren<UIRaycastArea>(true)
                .Single(area => area.name == "GameSpeedButton");

            Assert.IsTrue(hit.gameObject.activeInHierarchy);
            Assert.AreSame(
                preview.gameObject,
                ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Render_FullScreenPreviewInAShortViewport_ShowsTheWholeScreen(bool mainMenu)
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "strategy-width"),
                "strategy-width",
                "Strategy width",
                "1.0.0"
            );
            ((RectTransform)view.transform).sizeDelta = new Vector2(1100, 420);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    mainMenu
                        ? ContentEditorMainMenuSettings.PageKey
                        : ContentEditorContentSections.GetInterfacePageKey("Strategy view")
                )
            );
            Canvas.ForceUpdateCanvases();

            RectTransform preview = mainMenu
                ? (RectTransform)
                    view.GetComponentInChildren<ContentEditorMainMenuPreview>().transform
                : (RectTransform)
                    view.GetComponentInChildren<ContentEditorArtworkWindowPreview>()
                        .transform.Find("StrategyView");
            RectTransform viewport = preview.GetComponentInParent<ScrollRect>().viewport;
            Vector3[] corners = new Vector3[4];
            preview.GetWorldCorners(corners);
            Assert.That(preview.rect.height * preview.localScale.y, Is.GreaterThan(100f));
            foreach (Vector3 corner in corners)
            {
                Vector3 local = viewport.InverseTransformPoint(corner);
                Assert.That(local.x, Is.InRange(viewport.rect.xMin - 1, viewport.rect.xMax + 1));
                Assert.That(local.y, Is.InRange(viewport.rect.yMin - 1, viewport.rect.yMax + 1));
            }
        }

        [Test]
        public void Render_StrategyScreen_UsesTheMainMenuPreviewAndInlineArtworkLayout()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(1600, 900);
            Canvas.ForceUpdateCanvases();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            ContentEditorMainMenuPreview menu =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            RectTransform parent = (RectTransform)menu.transform.parent;
            RectInt menuRect = UILayout.GetSourceRect((RectTransform)menu.transform);
            Button playback = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ScreenPreviewPlayback");
            RectInt playbackRect = UILayout.GetSourceRect((RectTransform)playback.transform);

            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Strategy view"))
            );
            ContentEditorArtworkWindowPreview strategy =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();

            Assert.That(strategy.transform.parent, Is.SameAs(parent));
            Assert.That(
                UILayout.GetSourceRect((RectTransform)strategy.transform),
                Is.EqualTo(menuRect)
            );
            Assert.That(
                UILayout.GetSourceRect((RectTransform)playback.transform),
                Is.EqualTo(playbackRect)
            );
            Assert.That(playback.gameObject.activeInHierarchy, Is.True);
            Assert.That(GetInterfaceElementPicker().gameObject.activeInHierarchy, Is.False);
            ContentEditorFieldView[] rows = view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.That(rows.Length, Is.GreaterThan(1));
            Assert.That(
                rows.All(row =>
                    UILayout.GetSourceRect((RectTransform)row.transform).y >= menuRect.yMax
                ),
                Is.True
            );
            Assert.That(rows.Any(row => row.Field.IsMedia), Is.True);
            Assert.That(rows.Any(row => row.Field.Caption == "Draw order"), Is.True);
        }

        [Test]
        public void Render_StrategyScreen_ShowsTheFactionAutosaveIndicator()
        {
            ContentEditorTreeNode faction = ConfigureMessageTheme("Alliance");
            ContentPackEditorRecord theme = faction.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            const string address = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            var xml = XDocument.Parse(theme.Catalog.Document.Text);
            var root = xml.Descendants(nameof(FactionTheme)).Single();
            root.Element(nameof(FactionTheme.SaveIndicatorAnimation))?.Remove();
            root.Add(
                new XElement(
                    nameof(FactionTheme.SaveIndicatorAnimation),
                    new XElement(nameof(SpriteSheetAnimationTheme.ImagePath), address),
                    new XElement(nameof(SpriteSheetAnimationTheme.FrameCount), 1),
                    new XElement(nameof(SpriteSheetAnimationTheme.Columns), 1),
                    new XElement(nameof(SpriteSheetAnimationTheme.FramesPerSecond), 30)
                )
            );
            project.SetDocumentText(theme.Catalog.Document, xml.ToString());
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            view.SetInterfaceScope(theme.Key);
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Strategy view"))
            );

            RawImage medallion = view.GetComponentInChildren<StrategyHudView>()
                .GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == "Medallion");
            Assert.That(medallion.enabled, Is.True);
            Assert.That(medallion.texture, Is.SameAs(assets.GetTexture(address)));
            ContentPackEditorField asset = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(row => row.Field)
                .Single(field =>
                    field.Container?.Name == nameof(FactionTheme.SaveIndicatorAnimation)
                );
            Assert.That(asset.Value, Is.EqualTo(address));
            SpriteSheetAnimationView animation =
                medallion.GetComponentInParent<SpriteSheetAnimationView>();
            Button playback = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ScreenPreviewPlayback");
            Assert.That(animation.PlaybackPaused, Is.True);
            playback.onClick.Invoke();
            Assert.That(animation.PlaybackPaused, Is.False);
            playback.onClick.Invoke();
            Assert.That(animation.PlaybackPaused, Is.True);
            Assert.That(medallion.enabled, Is.True);
        }

        [Test]
        public void Render_StrategyAutosaveDragged_MovesTheAnimationAndLabelTogether()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Strategy view"))
            );
            Canvas.ForceUpdateCanvases();
            StrategyHudView hud = view.GetComponentInChildren<StrategyHudView>();
            RectTransform indicator = hud.SaveIndicatorTransform;
            ContentEditorArtworkEditTarget target =
                indicator.GetComponent<ContentEditorArtworkEditTarget>();
            Vector2Int initial = UILayout.GetSourceRect(indicator).position;
            Vector2Int delta = new(11, 5);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };

            Assert.That(target.Nudge(delta), Is.True);
            RenderForm();

            Assert.That(UILayout.GetSourceRect(indicator).position, Is.EqualTo(initial + delta));
            Assert.That(indicator.Find("Medallion"), Is.Not.Null);
            Assert.That(indicator.Find("SavingLabel"), Is.Not.Null);
        }

        [Test]
        public void Render_FirstAutosaveMoveUndone_RestoresTheAuthoredPosition()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Strategy view"))
            );
            Canvas.ForceUpdateCanvases();
            StrategyHudView hud = view.GetComponentInChildren<StrategyHudView>();
            RectTransform indicator = hud.SaveIndicatorTransform;
            ContentEditorArtworkEditTarget target =
                indicator.GetComponent<ContentEditorArtworkEditTarget>();
            Vector2Int initial = UILayout.GetSourceRect(indicator).position;
            Vector2Int delta = new(11, 5);
            view.ArtworkPlacementSubmitted += changes =>
            {
                using (project.BeginEdit("Move interface artwork"))
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
            };

            Assert.That(target.Nudge(delta), Is.True);
            RenderForm();
            Assert.That(UILayout.GetSourceRect(indicator).position, Is.EqualTo(initial + delta));
            Assert.That(project.Undo(), Is.True);
            RenderForm();

            Assert.That(UILayout.GetSourceRect(indicator).position, Is.EqualTo(initial));
        }

        [Test]
        public void Render_FleetDetailBackgroundMoved_AppliesTheAuthoredPosition()
        {
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                "Fleet window",
                new XElement(
                    nameof(StrategyWindowsTheme.Fleet),
                    new XElement(
                        nameof(FleetWindowTheme.DetailBackgroundImagePath),
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            SelectPage(page);
            const string member = nameof(FleetWindowLayout.DetailBackgroundArea);
            FleetWindowView fleet = view.GetComponentInChildren<FleetWindowView>();
            Vector2Int initial = fleet.LayoutRegions[member].Bounds.position;
            ContentEditorArtworkEditTarget target = fleet
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(item => item.name == "InterfaceRegion-" + member);
            Vector2Int delta = new(7, -4);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };

            Assert.That(target.Nudge(delta), Is.True);
            RenderForm();

            Assert.That(fleet.LayoutRegions[member].Bounds.position, Is.EqualTo(initial + delta));
        }

        [Test]
        public void Render_FleetRows_SelectAndMoveTheContainingList()
        {
            var page = ConfigureInterfaceWindow(
                "Fleet window",
                new XElement(
                    "Fleet",
                    new XElement(
                        "BannerImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            SelectPage(page);
            var preview = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            var fleet = preview.GetComponentInChildren<FleetWindowView>();
            var area = fleet.LayoutRegions[nameof(FleetWindowLayout.FleetListArea)].Control;
            var rows = area.GetComponentsInChildren<FleetListRowView>();
            Assert.That(rows.Length, Is.GreaterThan(1));
            Assert.That(area.GetComponent<CanvasGroup>().blocksRaycasts, Is.False);
            foreach (var row in rows)
                Assert.That(
                    row.GetComponentsInChildren<ContentEditorArtworkEditTarget>(),
                    Is.Empty
                );
            var target = preview
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(handle => handle.name == "InterfaceRegion-FleetListArea");
            Canvas.ForceUpdateCanvases();
            var rowRect = (RectTransform)rows[0].transform;
            preview.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 1,
                    position = RectTransformUtility.WorldToScreenPoint(
                        null,
                        rowRect.TransformPoint(rowRect.rect.center)
                    ),
                }
            );
            Assert.That(target.IsEditorSelected, Is.True);
            var initial = UILayout.GetSourceRect(area, fleet.transform);
            Vector2Int delta = new(6, 4);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (var change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            Assert.That(target.Nudge(delta), Is.True);
            RenderForm();
            Assert.That(
                UILayout.GetSourceRect(area, fleet.transform).position,
                Is.EqualTo(initial.position + delta)
            );
        }

        [Test]
        public void Render_EncyclopediaArticleBackgroundMoved_AppliesTheOffsetToTheDefaultImage()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Encyclopedia"))
            );
            ChooseInterfaceElement("Article background (shared)");
            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "DetailBackgroundImage");
            Vector2Int initial = UILayout.GetSourceRect(background.rectTransform).position;
            ContentEditorArtworkEditTarget target =
                background.GetComponent<ContentEditorArtworkEditTarget>();
            Vector2Int delta = new(3, 5);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };

            Assert.That(target.Nudge(delta), Is.True);
            RenderForm();

            Assert.That(
                UILayout.GetSourceRect(background.rectTransform).position,
                Is.EqualTo(initial + delta)
            );
            project.SetField(target.Placements.Single().Size.YField, "112");
            RenderForm();
            Assert.That(UILayout.GetSourceRect(background.rectTransform).height, Is.EqualTo(112));
            Assert.That(
                project
                    .Definition.WindowBackgrounds.Single(item =>
                        item.ID == ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName
                    )
                    .ImagePath,
                Is.Null.Or.Empty
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_MessageDefinitionWithBackgroundKey_ShowsArtworkOnlyInItsSidebarRow(
            bool hasBlankPath
        )
        {
            ConfigureMessageTheme("Alliance");
            ContentPackEditorCatalog messages = project
                .GetCatalogs()
                .Single(catalog =>
                    catalog.Records.Any(record => record.Kind == "MessageDefinition")
                );
            XDocument xml = XDocument.Parse(messages.Document.Text);
            xml.Root.Element("MessageDefinition")
                .Add(
                    new XElement(
                        "BackgroundImage",
                        new XAttribute("Key", "advice"),
                        hasBlankPath ? new XAttribute("Path", string.Empty) : null
                    )
                );
            project.SetDocumentText(messages.Document, xml.ToString());

            var catalogs = project.GetCatalogs();
            ContentPackEditorRecord record = catalogs
                .Single(catalog => catalog.Document.Address == messages.Document.Address)
                .Records.First(item => item.Kind == "MessageDefinition");
            ContentEditorNavigation navigation = new();
            navigation.Render(catalogs);
            string illustration = navigation.Find(record.Key).ImageAddress;
            Assert.That(illustration, Does.EndWith("/Strategy/Messages/Images/advice"));

            SelectRecord(record);
            Assert.That(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image => image.texture == assets.GetTexture(illustration)),
                Is.False
            );
        }

        [Test]
        public void Render_MainMenuPage_ShowsAuthoredMenuAndCommitsDragToPackLayout()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(ContentEditorMainMenuSettings.PageKey);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            SelectPage(page);
            Canvas.ForceUpdateCanvases();
            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            Transform viewport = preview.transform.Find("Viewport");
            RectTransform slot = (RectTransform)
                viewport.Find("MainMenuControls/LeftFactionLaunchButton");
            Vector2 origin = RectTransformUtility.WorldToScreenPoint(null, slot.position);
            Vector2 destination = RectTransformUtility.WorldToScreenPoint(
                null,
                viewport.TransformPoint(
                    viewport.InverseTransformPoint(slot.position) + new Vector3(80, -50, 0)
                )
            );
            Assert.IsNotNull(viewport.Find("Cockpit/GalaxySizeLever/Handle"));
            Assert.AreEqual(
                2,
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Count(field =>
                        field.Field?.MemberName == nameof(FactionTheme.MainMenuMedallionModelPath)
                    )
            );

            PointerEventData drag = new(null) { pressPosition = origin, position = origin };
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = destination;
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.endDragHandler);

            XElement layout = page.Record.Element.Element(
                nameof(ContentPackDefinition.MainMenuLayout)
            );
            Assert.IsNotNull(layout);
            Assert.AreEqual(80, (int)layout.Element(nameof(MainMenuLayout.LeftLaunchX)));
            Assert.AreEqual(50, (int)layout.Element(nameof(MainMenuLayout.LeftLaunchY)));
            SelectPage(page);
            Assert.IsTrue(view.Validate());
        }

        [Test]
        public void Render_MainMenuPreview_ShowsEverySelectionOverlay()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            Image[] overlays = preview
                .EditableControls.Select(control => control.Selection)
                .Where(overlay => overlay != null)
                .ToArray();

            Assert.AreEqual(7, overlays.Length);
            Assert.IsTrue(
                overlays.All(overlay =>
                    overlay.isActiveAndEnabled && overlay.canvasRenderer.GetAlpha() == 1f
                )
            );
        }

        [Test]
        public void Render_MainMenuPlanetBackdrop_LabelsPickerAsStaticImageOverride()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            ContentPackEditorField field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(control => control.Field)
                .Single(value =>
                    value?.MemberName == nameof(MainMenuControlLayout.ImagePath)
                    && (string)value.Container.Attribute("ID") == "Planet"
                );

            Assert.AreEqual("Static image override", field.Caption);
        }

        [Test]
        public void Render_MainMenuDifficultyArtwork_ShowsBuiltInModelName()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control =>
                    control.Field?.MediaType == ContentPackEditorMediaType.Model
                    && (string)control.Field.Container.Attribute("ID") == "EasyDifficultyToggle"
                );

            Assert.AreEqual(
                "X-wing",
                field
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "SelectedMedia")
                    .text
            );
        }

        [TestCase("EasyDifficultyToggle")]
        [TestCase("SmallGalaxyToggle")]
        public void Render_MainMenuControlDragged_KeepsPositionThroughViewportResize(string id)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
                view.Refresh();
            };
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            Canvas.ForceUpdateCanvases();
            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            RectTransform viewport = (RectTransform)preview.transform.Find("Viewport");
            MainMenuArtwork.Control control = preview.EditableControls.Single(item =>
                item.ID == id
            );
            RectTransform target = control.Target;
            Vector2 selectionOrigin = control.Selection.rectTransform.anchoredPosition;
            Vector2 original = target.anchoredPosition;
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, target.position);
            Vector2 destination = RectTransformUtility.WorldToScreenPoint(
                null,
                viewport.TransformPoint(
                    viewport.InverseTransformPoint(target.position) + new Vector3(40, -30, 0)
                )
            );
            PointerEventData drag = new(null) { pressPosition = start, position = start };
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = destination;
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.endDragHandler);

            viewport.sizeDelta += Vector2.one;
            Canvas.ForceUpdateCanvases();

            Assert.AreEqual(original + new Vector2(40, -30), target.anchoredPosition);
            Assert.AreEqual(selectionOrigin, control.Selection.rectTransform.anchoredPosition);
        }

        [Test]
        public void Render_MainMenuSelectedLaunchButtonDraggedFromEdge_ResizesInsteadOfMoving()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            Canvas.ForceUpdateCanvases();
            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            RectTransform target = preview.LaunchControls[0];
            ContentEditorArtworkEditTarget hotspot =
                target.GetComponentInChildren<ContentEditorArtworkEditTarget>();
            RectTransform hitArea = (RectTransform)hotspot.transform;
            Vector3 edge = hitArea.TransformPoint(
                new Vector3(hitArea.rect.xMax - 1, hitArea.rect.center.y)
            );
            Vector2 selection = RectTransformUtility.WorldToScreenPoint(
                null,
                hitArea.TransformPoint(hitArea.rect.center)
            );
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, edge);
            List<IReadOnlyList<ContentEditorArtworkPlacementChange>> submissions = new();
            view.ArtworkPlacementSubmitted += submitted => submissions.Add(submitted);
            EventSystem previous = EventSystem.current;
            GameObject eventObject = new("Main menu events", typeof(EventSystem));
            EventSystem events = eventObject.GetComponent<EventSystem>();
            UIComponentTestHelper.InvokeLifecycle(events, "OnEnable");
            EventSystem.current = events;
            try
            {
                preview.OnPointerClick(
                    new PointerEventData(events)
                    {
                        button = PointerEventData.InputButton.Left,
                        position = selection,
                    }
                );
                events.SetSelectedGameObject(null);
                PointerEventData drag = new(events)
                {
                    button = PointerEventData.InputButton.Left,
                    pressPosition = start,
                    position = start,
                };

                preview.OnBeginDrag(drag);
                drag.position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    edge + target.TransformVector(new Vector3(8, 0, 0))
                );
                preview.OnDrag(drag);
                Assert.That(hotspot.ActiveResizeEdges, Is.EqualTo(Vector2Int.right));
                preview.OnEndDrag(drag);
            }
            finally
            {
                UIComponentTestHelper.InvokeLifecycle(events, "OnDisable");
                UnityEngine.Object.DestroyImmediate(eventObject);
                if (previous != null)
                    EventSystem.current = previous;
            }

            Assert.That(
                submissions.Select(submission =>
                    string.Join(",", submission.Select(change => change.Field.MemberName))
                ),
                Is.EqualTo(
                    new[]
                    {
                        nameof(MainMenuLayout.LeftLaunchX)
                            + ","
                            + nameof(MainMenuControlSize.Width),
                    }
                )
            );
        }

        [Test]
        public void Render_MainMenuSelectorDragged_MovesOnlyItsSelectionArtwork()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(ContentEditorMainMenuSettings.PageKey);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
                view.Refresh();
            };
            SelectPage(page);
            Canvas.ForceUpdateCanvases();
            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            RectTransform viewport = (RectTransform)preview.transform.Find("Viewport");
            MainMenuArtwork.Control control = preview.EditableControls.Single(item =>
                item.ID == "SmallGalaxyToggle"
            );
            RectTransform selector = control.Selection.rectTransform;
            Vector2 originalIcon = control.Target.anchoredPosition;
            Vector2 originalSelector = selector.anchoredPosition;
            Texture2D texture = assets.GetReadableTexture(
                control.Selection.GetComponent<ContentSpriteBinding>().Address
            );
            int pixel = Array.FindIndex(texture.GetPixels32(), color => color.a == byte.MaxValue);
            Assert.That(pixel, Is.GreaterThanOrEqualTo(0));
            Vector2 uv = new(
                (pixel % texture.width + 0.5f) / texture.width,
                (pixel / texture.width + 0.5f) / texture.height
            );
            Vector3 start = selector.TransformPoint(
                selector.rect.min + Vector2.Scale(selector.rect.size, uv)
            );
            Vector2 delta = new(40, -30);
            Vector2 origin = RectTransformUtility.WorldToScreenPoint(null, start);
            Vector2 destination = RectTransformUtility.WorldToScreenPoint(
                null,
                viewport.TransformPoint(viewport.InverseTransformPoint(start) + (Vector3)delta)
            );
            PointerEventData drag = new(null) { pressPosition = origin, position = origin };

            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position = destination;
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(preview.gameObject, drag, ExecuteEvents.endDragHandler);

            Assert.AreEqual(originalIcon, control.Target.anchoredPosition);
            Assert.AreEqual(originalSelector + delta, selector.anchoredPosition);
            XElement placement = page
                .Record.Element.Element(nameof(ContentPackDefinition.MainMenuLayout))
                .Elements("Control")
                .Single(element => (string)element.Attribute("ID") == control.ID);
            Assert.AreEqual(40, (int)placement.Element(nameof(MainMenuControlLayout.SelectionX)));
            Assert.AreEqual(30, (int)placement.Element(nameof(MainMenuControlLayout.SelectionY)));
        }

        [Test]
        public void Render_MainMenuPage_OffersDrawOrderWithoutCoordinateInputs()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            string[] numericFields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Where(control => control.Field?.IsNumber == true)
                .Select(control => control.Field.MemberName)
                .ToArray();
            Assert.That(numericFields, Is.Not.Empty.And.All.EqualTo("Order"));
        }

        [Test]
        public void Render_MainMenuExitArtwork_TracksThePackImageField()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            ContentEditorArtworkEditTarget exit =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(target => target.transform.parent.name == "ExitButton");

            Assert.AreEqual(ContentPackEditorMediaType.Image, exit.Field.MediaType);
            Assert.AreEqual("ExitButton", (string)exit.Field.Container.Attribute("ID"));
        }

        [Test]
        public void Render_DefaultExit_ShowsOnlyThe3DLever()
        {
            SelectMainMenu();
            ContentEditorFieldView field = ExitImageFields().Single();

            Assert.AreEqual(nameof(MainMenuControlLayout.ImagePath), field.Field.MemberName);
            Assert.AreEqual(
                "3D lever",
                field
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "SelectedMedia")
                    .text
            );
        }

        [TestCase("Image...", nameof(MainMenuControlLayout.ImagePath))]
        [TestCase("Animation sheet...", nameof(MainMenuControlLayout.AnimationImagePath))]
        public void Render_ExitPicker_ImportsTheChosenReplacement(string choice, string member)
        {
            SelectMainMenu();
            ContentPackEditorField requested = null;
            view.ImportRequested += field => requested = field;

            ChooseExitArtwork(choice);

            Assert.AreEqual(member, requested.MemberName);
            Assert.AreEqual("ExitButton", (string)requested.Container.Attribute("ID"));
        }

        [TestCase("Image...", "Animation sheet...")]
        [TestCase("Animation sheet...", "Image...")]
        public void Render_ExitArtworkTypeChanged_KeepsPressedImageAndSupportsUndo(
            string initial,
            string replacement
        )
        {
            const string image = "Application/MainMenu/UI/ui_mainmenu_multiplayer_icon";
            const string animation = "Application/MainMenu/UI/ui_mainmenu_exit_animation";
            const string pressed = "Application/MainMenu/UI/ui_mainmenu_exit_pressed";
            SelectMainMenu();
            view.ImportRequested += field =>
                project.SetField(
                    field,
                    field.MemberName == "AnimationImagePath" ? animation : image
                );
            ChooseExitArtwork(initial);
            SelectMainMenu();
            project.SetField(
                ExitImageFields().Single(item => item.Field.MemberName == "PressedImagePath").Field,
                pressed
            );
            SelectMainMenu();

            ChooseExitArtwork(replacement);
            SelectMainMenu();

            MainMenuControlLayout exit = project.Definition.MainMenuLayout.FindControl(
                "ExitButton"
            );
            Assert.AreEqual(replacement == "Image..." ? image : null, exit.ImagePath);
            Assert.AreEqual(
                replacement == "Animation sheet..." ? animation : null,
                exit.AnimationImagePath
            );
            Assert.AreEqual(pressed, exit.PressedImagePath);
            CollectionAssert.AreEquivalent(
                new[] { replacement == "Image..." ? image : animation, pressed },
                ExitImageFields().Select(item => item.Field.Value)
            );
            Assert.IsTrue(project.Undo());
            SelectMainMenu();
            exit = project.Definition.MainMenuLayout.FindControl("ExitButton");
            Assert.AreEqual(initial == "Image..." ? image : null, exit.ImagePath);
            Assert.AreEqual(
                initial == "Animation sheet..." ? animation : null,
                exit.AnimationImagePath
            );
            CollectionAssert.AreEquivalent(
                new[] { initial == "Image..." ? image : animation, pressed },
                ExitImageFields().Select(item => item.Field.Value)
            );
        }

        [Test]
        public void Render_ExitOverrides_RestoresTheLeverInOneUndoableEdit()
        {
            SelectMainMenu();
            project.SetField(
                ExitImageFields().Single().Field,
                "Application/MainMenu/UI/ui_mainmenu_multiplayer_icon"
            );
            SelectMainMenu();
            ContentPackEditorField pressed = ExitImageFields()
                .Single(item =>
                    item.Field.MemberName == nameof(MainMenuControlLayout.PressedImagePath)
                )
                .Field;
            project.SetField(pressed, "Application/MainMenu/UI/ui_mainmenu_exit_pressed");
            SelectMainMenu();

            ChooseExitArtwork("Use 3D lever");
            SelectMainMenu();

            Assert.IsEmpty(ExitImageFields().Single().Field.Value);
            Assert.IsTrue(project.Undo());
            SelectMainMenu();
            CollectionAssert.AreEquivalent(
                new[]
                {
                    "Application/MainMenu/UI/ui_mainmenu_multiplayer_icon",
                    "Application/MainMenu/UI/ui_mainmenu_exit_pressed",
                },
                ExitImageFields().Select(item => item.Field.Value)
            );
        }

        [Test]
        public void Render_MainMenuCommandArtwork_OffersThePressedImages()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(row => row.Field)
                    .Where(field =>
                        field?.MemberName == nameof(MainMenuControlLayout.PressedImagePath)
                    )
                    .Select(field => (string)field.Container.Attribute("ID")),
                Is.SupersetOf(new[] { "CreditsButton", "MultiplayerButton" })
            );
        }

        [Test]
        public void Render_DefaultExit_UsesTheMountedHandleForItsThumbnail()
        {
            SelectMainMenu();
            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            RawImage handle = preview
                .EditableControls.Single(item => item.ID == "ExitButton")
                .Target.Find("ExitPlate/Handle")
                .GetComponent<RawImage>();
            RawImage thumbnail = MenuThumbnail("ExitButton").GetComponent<RawImage>();

            Assert.IsInstanceOf<RenderTexture>(handle.texture);
            Assert.AreSame(handle.texture, thumbnail.texture);
            Assert.AreEqual(handle.uvRect, thumbnail.uvRect);
        }

        [Test]
        public void Render_DefaultExitThumbnail_OffersBothReplacementTypes()
        {
            SelectMainMenu();
            ContentEditorMenuCommand[] choices = null;
            view.ArtworkMenuRequested += (_, commands) => choices = commands;

            MenuThumbnail("ExitButton")
                .OnPointerClick(new PointerEventData(null) { clickCount = 2 });

            CollectionAssert.AreEqual(
                new[] { "Image...", "Animation sheet..." },
                choices.Select(item => item.Text)
            );
        }

        [Test]
        public void Render_MainMenuMultiplayerThumbnail_OpensImageImportDirectly()
        {
            SelectMainMenu();
            ContentPackEditorField requested = null;
            view.ImportRequested += field => requested = field;
            ContentEditorArtworkEditTarget thumbnail = MenuThumbnail("MultiplayerButton");

            thumbnail.OnPointerClick(new PointerEventData(null) { clickCount = 2 });

            Assert.AreSame(thumbnail.Field, requested);
        }

        [Test]
        public void Render_MainMenuSelectionArtwork_BindsItsOwnMediaField()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            MainMenuArtwork.Control galaxy = preview.EditableControls.Single(control =>
                control.ID == "SmallGalaxyToggle"
            );
            ContentEditorArtworkEditTarget target =
                galaxy.Selection.GetComponentInChildren<ContentEditorArtworkEditTarget>();

            Assert.IsNotNull(target);
            Assert.AreEqual(
                nameof(MainMenuControlLayout.SelectionImagePath),
                target.Field.MemberName
            );
            Assert.AreEqual("SmallGalaxyToggle", (string)target.Field.Container.Attribute("ID"));
        }

        [Test]
        public void Render_MainMenuCustomExitAnimation_ShowsFirstFrameAndFollowsPlayback()
        {
            const string animationPath = "Pack/PreviewFrames/exit-animation";
            string frameDirectory = Path.Combine(project.PackRootPath, "PreviewFrames");
            Directory.CreateDirectory(frameDirectory);
            string source = TestContent.Pack.FileResolver.ResolveFile(
                "Application/MainMenu/UI/ui_mainmenu_exit_animation",
                ".png",
                ".jpg",
                ".jpeg"
            );
            File.Copy(
                source,
                Path.Combine(frameDirectory, "exit-animation" + Path.GetExtension(source))
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(ContentEditorMainMenuSettings.PageKey);
            XDocument document = XDocument.Parse(page.Record.Catalog.Document.Text);
            XElement layout = document.Root.Element(nameof(ContentPackDefinition.MainMenuLayout));
            if (layout == null)
            {
                layout = new XElement(nameof(ContentPackDefinition.MainMenuLayout));
                document.Root.Add(layout);
            }
            XElement exit = layout
                .Elements("Control")
                .SingleOrDefault(control => (string)control.Attribute("ID") == "ExitButton");
            if (exit == null)
            {
                exit = new XElement("Control", new XAttribute("ID", "ExitButton"));
                layout.Add(exit);
            }
            exit.SetElementValue(nameof(MainMenuControlLayout.ImagePath), null);
            exit.SetElementValue(nameof(MainMenuControlLayout.AnimationImagePath), animationPath);
            project.SetDocumentText(page.Record.Catalog.Document, document.ToString());
            assets = new ContentAssets(project.CreateResolver());
            navigation.Render(project.GetCatalogs());

            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            ContentEditorMainMenuPreview preview =
                view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            Image exitImage =
                preview.EditableControls.Single(control => control.ID == "ExitButton").Graphic
                as Image;
            UISpriteAnimation animation = exitImage.GetComponent<UISpriteAnimation>();
            Assert.AreSame(assets.GetTexture(animationPath), exitImage.sprite.texture);
            Assert.IsFalse(animation.enabled);

            preview.SetPlayback(true);

            Assert.IsTrue(animation.enabled);
        }

        [Test]
        public void Render_MainMenuGalaxyArtwork_ExposesSeparateSelectionImage()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));

            ContentPackEditorField[] images = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(control => control.Field)
                .Where(field =>
                    field?.MediaType == ContentPackEditorMediaType.Image
                    && (string)field.Container.Attribute("ID") == "SmallGalaxyToggle"
                )
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(MainMenuControlLayout.ImagePath),
                    nameof(MainMenuControlLayout.SelectionImagePath),
                },
                images.Select(field => field.MemberName)
            );
        }

        [Test]
        public void Render_AIDecisionIntervals_ExposesOnlyPositiveDecisionValues()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            navigation.SetExpanded(true);
            ContentEditorTreeNode page = navigation
                .GetRows(string.Empty)
                .Single(node => node.Caption == "AI decisions");

            SelectPage(page);

            Assert.AreEqual(3, page.Fields.Count);
            CollectionAssert.AreEquivalent(
                new[] { "Easy", "Medium", "Hard" },
                page.Fields.Select(field => field.XmlElement.Parent.Element("Key").Value)
            );
            Assert.IsTrue(page.Fields.All(field => field.MemberName == "Value" && field.IsNumber));
            Assert.AreEqual(
                3,
                view.GetComponentsInChildren<TMP_InputField>().Count(input => input.interactable)
            );
            ContentPackEditorField field = page.Fields.First();
            Assert.Throws<ArgumentException>(() => project.SetField(field, "0"));
            project.SetField(field, "13");
            Assert.AreEqual("13", field.Value);
        }

        [Test]
        public void Render_FactionMissionRestrictions_UsesNamedCheckboxesForTheAuthoredSelection()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/Alliance");
            SelectPage(page);
            RenderSection("General");
            ContentEditorFieldView control = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field =>
                    field
                        .GetComponentsInChildren<TMP_Text>(true)
                        .Any(label => label.name == "Label" && label.text == "Disabled missions")
                );
            Assert.IsNull(control.GetComponentInChildren<TMP_InputField>());
            var options = control.GetComponentsInChildren<UICheckboxView>();
            UICheckboxView checkbox = options.Single(choice =>
                choice.GetComponentInChildren<TMP_Text>().text == "Diplomacy"
            );
            ContentPackEditorField field = page.Fields.Single(item =>
                item.MemberName == "DisallowedMissionTypeIDs"
            );
            Assert.AreEqual(field.Values.Contains("Diplomacy"), checkbox.IsChecked);
            Assert.AreEqual(field.Choices.Count, options.Length);
            Canvas.ForceUpdateCanvases();
            foreach (UICheckboxView option in options)
            {
                TMP_Text caption = option.GetComponentInChildren<TMP_Text>();
                Assert.That(
                    caption.rectTransform.rect.width,
                    Is.GreaterThanOrEqualTo(caption.GetPreferredValues(caption.text).x),
                    caption.text
                );
            }
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("Alliance")]
        [TestCase("Empire")]
        public void Render_FactionIdentity_DisplaysTheConfiguredIcon(string faction)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/" + faction);
            ContentPackEditorField icon = page.Fields.Single(field =>
                field.MemberName == nameof(ContentFactionDefinition.EditorIconImagePath)
            );

            string address = $"Pack/Factions/{faction}/faction-icon";
            project.SetField(icon, address);
            navigation.Render(project.GetCatalogs());

            SelectPage(navigation.Find(page.Key));

            Texture2D expected = assets.GetSmoothTexture(address);
            Assert.That(expected, Is.Not.Null);
            Assert.That(
                view.GetComponentsInChildren<RawImage>().Any(image => image.texture == expected),
                Is.True
            );
        }

        [TestCase(420)]
        [TestCase(800)]
        [TestCase(1700)]
        public void Render_FactionIcon_KeepsActionsBesideTheIconAndFileName(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/Alliance");
            ContentPackEditorField icon = page.Fields.Single(field =>
                field.MemberName == nameof(ContentFactionDefinition.EditorIconImagePath)
            );
            project.SetField(icon, "Pack/Factions/Alliance/faction-icon");
            SelectPage(page);
            Canvas.ForceUpdateCanvases();

            RectTransform row = (RectTransform)
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field.MemberName == icon.MemberName)
                    .transform;
            RectInt preview = UILayout.GetSourceRect((RectTransform)row.Find("Preview"));
            RectInt change = UILayout.GetSourceRect((RectTransform)row.Find("Import"));
            RectInt file = UILayout.GetSourceRect((RectTransform)row.Find("SelectedMedia"));
            Assert.That(preview.xMin, Is.LessThanOrEqualTo(144));
            Assert.That(change.xMin - preview.xMax, Is.InRange(4, 12));
            Assert.That(change.xMax, Is.LessThanOrEqualTo(row.rect.width));
            Assert.That(file.yMax, Is.LessThanOrEqualTo(row.rect.height));
            Assert.That(file.Overlaps(change), Is.False);
            Assert.That(file.Overlaps(preview), Is.False);
            if (width == 1700)
                Assert.That(file.xMin - change.xMax, Is.InRange(4, 16));
        }

        [TestCase("Officer", "Encyclopedia")]
        [TestCase("GameGenerationConfig", "Support")]
        [TestCase("Faction", "Ship names")]
        [TestCase("Faction", "Messages")]
        [TestCase("Faction", "Cutscenes")]
        public void Render_InspectorSections_KeepFieldsInsidePaddedPanels(string kind, string tab)
        {
            if (kind == "Faction")
            {
                ContentEditorNavigation navigation = new();
                navigation.Render(project.GetCatalogs());
                SelectPage(navigation.Find("factions/Alliance"));
            }
            else
                SelectRecord(
                    project
                        .GetCatalogs()
                        .SelectMany(catalog => catalog.Records)
                        .First(record => record.Kind == kind)
                );
            RenderSection(tab);
            Canvas.ForceUpdateCanvases();
            ScrollAreaView scroll = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            var fields = scroll.ContentRoot.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.That(fields, Is.Not.Empty);
            foreach (var field in fields)
            {
                var card = field.transform.parent.GetComponent<ContentEditorCardView>();
                Assert.That(card, Is.Not.Null, field.name);
                Assert.That(card.transform.parent, Is.SameAs(scroll.ContentRoot));
                Assert.That(
                    card.RectTransform.rect.width,
                    Is.EqualTo(scroll.ViewportWidth).Within(1)
                );
                AssertPaddedChild(card, (RectTransform)field.transform);
            }
        }

        [Test]
        public void Render_FactionIcon_PlacesPickerWithIdentityFields()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("General");
            Canvas.ForceUpdateCanvases();

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            ContentEditorFieldView icon = fields.Single(control =>
                control.Field.MemberName == nameof(ContentFactionDefinition.EditorIconImagePath)
            );
            ContentEditorFieldView headquarters = fields.Single(control =>
                control.Field.MemberName == "HQInstanceID"
            );
            var root = view.GetComponent<ScrollAreaLayout>().ScrollArea.ContentRoot;
            RectInt iconBounds = UILayout.GetSourceRect((RectTransform)icon.transform, root);
            RectInt headquartersBounds = UILayout.GetSourceRect(
                (RectTransform)headquarters.transform,
                root
            );
            Assert.That(iconBounds.yMax, Is.LessThan(headquartersBounds.yMin));
        }

        [TestCase("RefinementMultiplier")]
        [TestCase("ResourceProcessingPointsPerFacility")]
        public void Render_FactionEconomyRules_ShowsHelpInsideEachFieldRow(string member)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("General");
            Canvas.ForceUpdateCanvases();

            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == member);
            HelpTooltipView help = field.GetComponentInChildren<HelpTooltipView>();
            RectInt bounds = UILayout.GetSourceRect((RectTransform)help.transform);
            RectTransform row = (RectTransform)field.transform;

            Assert.That(bounds.yMin, Is.GreaterThanOrEqualTo(0));
            Assert.That(bounds.yMax, Is.LessThanOrEqualTo(row.rect.height));
            Assert.That(field.Field.HelpText, Is.Not.Empty);
        }

        [Test]
        public void FocusField_FieldBelowViewport_AlignsRowWithViewportTop()
        {
            ScrollAreaLayout fields = view.GetComponent<ScrollAreaLayout>();
            ((RectTransform)fields.transform).SetSizeWithCurrentAnchors(
                RectTransform.Axis.Vertical,
                120
            );
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            Canvas.ForceUpdateCanvases();
            RectTransform root = fields.ScrollArea.ContentRoot;
            var target = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(row =>
                    (Row: row, Top: UILayout.GetSourceRect((RectTransform)row.transform, root).y)
                )
                .Where(candidate => candidate.Top > 120)
                .OrderBy(candidate => candidate.Top)
                .First();

            Assert.IsTrue(view.FocusField(target.Row.Field));

            Assert.AreEqual(target.Top, root.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void Render_PlanetEncyclopedia_EditsEmbeddedDataBeforeTheStandaloneArticle()
        {
            ContentPackEditorRecord article = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "EncyclopediaEntry"
                    && record.Element.Element("Category")?.Value == "System"
                );
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(sector => sector.Planets)
                .Single(record => record.ID == article.ID);
            SelectRecord(planet);
            RenderSection("Encyclopedia");
            TMP_InputField description = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "EncyclopediadescriptionField")
                .GetComponentInChildren<TMP_InputField>();
            string articleBefore = article.Catalog.Document.Text;
            description.SetTextWithoutNotify("New planet article");
            description.onEndEdit.Invoke(description.text);
            Assert.AreEqual("New planet article", planet.GetField("EncyclopediaDescription").Value);
            Assert.AreEqual(articleBefore, article.Catalog.Document.Text);
            Assert.IsTrue(project.Undo());
        }

        [TestCase(420)]
        [TestCase(1500)]
        public void Render_MissionTiming_KeepsEachInputBesideItsCaption(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("missions/Espionage"));
            RenderSection("Rules");
            Canvas.ForceUpdateCanvases();

            foreach (
                var (member, caption) in new[]
                {
                    ("Base", "Base ticks"),
                    ("Spread", "Random additional ticks"),
                }
            )
            {
                TMP_Text label = view.GetComponentsInChildren<TMP_Text>()
                    .Single(text => text.text == caption);
                var input = view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(control =>
                        control.Field?.MemberName == member
                        && control.Field.XmlElement.Parent?.Parent?.Name == "TickRanges"
                    )
                    .GetComponentInChildren<TMP_InputField>();
                RectTransform row = (RectTransform)label.transform.parent;
                label.ForceMeshUpdate();
                Bounds labelBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                    row,
                    label.transform
                );
                float visibleRight = row.InverseTransformPoint(
                    label.transform.TransformPoint(
                        new Vector3(label.textInfo.lineInfo[0].maxAdvance, 0, 0)
                    )
                ).x;
                if (label.GetComponentInChildren<HelpTooltipView>() is { } help)
                    visibleRight = Mathf.Max(
                        visibleRight,
                        RectTransformUtility
                            .CalculateRelativeRectTransformBounds(row, help.transform)
                            .max.x
                    );
                Bounds inputBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                    row,
                    input.transform
                );
                Assert.That(inputBounds.min.x - visibleRight, Is.InRange(4f, 16f), caption);
                Assert.That(inputBounds.min.y, Is.LessThan(labelBounds.max.y), caption);
                Assert.That(inputBounds.max.y, Is.GreaterThan(labelBounds.min.y), caption);
            }
        }

        [Test]
        public void Render_MissionRules_UsesOnlyItsOwnSettingsAndCenteredSuccessTable()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("missions/Diplomacy");
            SelectPage(page);
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>().Any(label => label.text == "Mission rules")
            );
            RenderSection("Rules");
            ContentEditorNumericGrid grid = new(
                page.Fields.Where(field => field.Record.Kind == "GameConfig").ToArray(),
                page.MissionID
            );
            TMP_Text tablesHeading = view.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.text == "Probability tables");
            Assert.AreEqual("Probability tables", tablesHeading.text);
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Shared settings")
            );
            CollectionAssert.AreEqual(new[] { "Success" }, grid.Columns);
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.Contains(" / Game modifier / "))
            );
            int column = grid.Columns.ToList().IndexOf("Success");
            Assert.GreaterOrEqual(column, 0);
            Assert.IsNull(grid.GetCell(-20, column));
            foreach (int score in grid.Scores)
                for (int table = 0; table < grid.Columns.Count; table++)
                {
                    ContentEditorFieldView cell =
                        view.GetComponentsInChildren<ContentEditorFieldView>()
                            .Single(item =>
                                item.name == "Probability" + table + "Score" + score + "Field"
                            );
                    TMP_InputField value = cell.GetComponentInChildren<TMP_InputField>();
                    Assert.IsTrue(value.interactable);
                    Assert.IsFalse(value.readOnly);
                    Assert.AreEqual(grid.GetCell(score, table).Value, value.text);
                    RectTransform rect = (RectTransform)cell.transform;
                    Bounds control = RectTransformUtility.CalculateRelativeRectTransformBounds(
                        rect,
                        value.transform
                    );
                    Assert.That(control.center.x, Is.EqualTo(rect.rect.center.x).Within(0.01f));
                    Assert.That(control.center.y, Is.EqualTo(rect.rect.center.y).Within(0.01f));
                    Assert.AreEqual(TextAlignmentOptions.Center, value.textComponent.alignment);
                }
            Assert.IsFalse(project.IsDirty);
            ContentPackEditorField target = grid.GetCell(0, column);
            string before = target.Value;
            TMP_InputField input = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "Probability" + column + "Score0Field")
                .GetComponentInChildren<TMP_InputField>();
            input.SetTextWithoutNotify("43");
            input.onEndEdit.Invoke(input.text);
            Assert.AreEqual("43", target.Value);
            Assert.IsTrue(project.Undo());
            RenderForm();
            page = navigation.Find("missions/Diplomacy");
            ContentPackEditorRecord rules = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Rules")
                .Records.Single();
            Assert.AreEqual(
                before,
                rules
                    .Element.Element("ProbabilityTables")
                    .Element("Mission")
                    .Element("Diplomacy")
                    .Elements("Entry")
                    .Single(entry => entry.Element("Key").Value == "0")
                    .Element("Value")
                    .Value
            );
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.text == "GameConfig" || label.text.Contains("Inherited from")
                    )
            );
        }

        [TestCase("0")]
        [TestCase("37")]
        public void Render_EmptyProbabilityCell_SavesAndReloadsAnEnteredValue(string value)
        {
            ContentEditorNumericGrid grid = SelectSharedMissionRules();
            int column = grid.Columns.ToList().IndexOf("Foil");
            Assert.AreEqual(string.Empty, grid.GetCell(0, column).Value);
            TMP_InputField input = ProbabilityInput(0, column);
            input.SetTextWithoutNotify(value);
            input.onEndEdit.Invoke(input.text);
            Assert.AreEqual(value, ProbabilityValue(0));
            ContentPackEditorStorage.Save(project);
            ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                folder
            );
            Assert.AreEqual(
                value,
                reopened
                    .GetCatalogs()
                    .Single(catalog => catalog.Name == "Rules")
                    .Records.Single()
                    .Element.Element("ProbabilityTables")
                    .Element("Mission")
                    .Element("Foil")
                    .Elements("Entry")
                    .Single(entry => entry.Element("Key").Value == "0")
                    .Element("Value")
                    .Value
            );
        }

        [TestCase("text")]
        [TestCase("3.5")]
        [TestCase("2147483648")]
        public void Render_EmptyProbabilityCell_RejectsInvalidNumbersWithoutAddingAnEntry(
            string value
        )
        {
            ContentEditorNumericGrid grid = SelectSharedMissionRules();
            int column = grid.Columns.ToList().IndexOf("Foil");
            TMP_InputField input = ProbabilityInput(0, column);
            input.SetTextWithoutNotify(value);
            input.onEndEdit.Invoke(input.text);
            Assert.IsTrue(input.GetComponentInParent<ContentEditorFieldView>().HasError);
            Assert.AreEqual(string.Empty, ProbabilityValue(0));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_OptionalProbabilityCell_ClearsRetypesAndRestoresThroughHistory()
        {
            ContentEditorNumericGrid grid = SelectSharedMissionRules();
            int column = grid.Columns.ToList().IndexOf("Foil");
            string before = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Rules")
                .Document.Text;
            TMP_InputField input = ProbabilityInput(0, column);
            foreach (string value in new[] { "37", "", "64" })
            {
                input.SetTextWithoutNotify(value);
                input.onEndEdit.Invoke(input.text);
                Assert.IsFalse(input.GetComponentInParent<ContentEditorFieldView>().HasError);
                Assert.AreEqual(value, ProbabilityValue(0));
            }
            Assert.AreEqual(
                1,
                project
                    .GetCatalogs()
                    .Single(catalog => catalog.Name == "Rules")
                    .Records.Single()
                    .Element.Element("ProbabilityTables")
                    .Element("Mission")
                    .Element("Foil")
                    .Elements("Entry")
                    .Count(entry => entry.Element("Key").Value == "0")
            );
            for (int step = 0; step < 3; step++)
                Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                before,
                project.GetCatalogs().Single(catalog => catalog.Name == "Rules").Document.Text
            );
            for (int step = 0; step < 3; step++)
                Assert.IsTrue(project.Redo());
            RenderForm();
            Assert.AreEqual("64", SelectSharedMissionRules().GetCell(0, column).Value);
        }

        [Test]
        public void Render_EmptyProbabilityColumn_RemainsAvailableForNewValues()
        {
            ContentEditorNumericGrid grid = SelectSharedMissionRules();
            int column = grid.Columns.ToList().IndexOf("Foil");
            foreach (
                int score in grid.Scores.Where(score =>
                    grid.GetCell(score, column).Value.Length > 0
                )
            )
                project.SetField(grid.GetCell(score, column), string.Empty);
            RenderForm();
            grid = SelectSharedMissionRules();
            column = grid.Columns.ToList().IndexOf("Foil");
            Assert.GreaterOrEqual(column, 0);
            Assert.IsTrue(grid.Scores.All(score => grid.GetCell(score, column).Value.Length == 0));
            TMP_InputField input = ProbabilityInput(0, column);
            input.SetTextWithoutNotify("45");
            input.onEndEdit.Invoke(input.text);
            Assert.AreEqual("45", ProbabilityValue(0));
        }

        [Test]
        public void Render_FactionReferenceArticle_EditsItsOwnDocumentAndSupportsUndo()
        {
            ContentEditorNavigation navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/Alliance");
            ContentPackEditorRecord article = page.RelatedRecords.Single(record =>
                record.Kind == "EncyclopediaEntry" && record.ID == "FLEET"
            );
            string before = article.Element.Element("Description").Value;
            SelectPage(page);
            RenderSection("Encyclopedia");
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Fleet encyclopedia")
            );
            ContentEditorFieldView control = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "DescriptionField");
            TMP_InputField input = control.GetComponentInChildren<TMP_InputField>();
            input.SetTextWithoutNotify("Edited fleet article");
            input.onEndEdit.Invoke(input.text);
            Assert.AreEqual("Edited fleet article", article.Element.Element("Description").Value);
            Assert.IsTrue(project.Undo());
            RenderForm();
            Assert.AreEqual(
                before,
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.name == "DescriptionField")
                    .GetComponentInChildren<TMP_InputField>()
                    .text
            );
            Assert.IsTrue(project.Redo());
            RenderForm();
            Assert.AreEqual(
                "Edited fleet article",
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.name == "DescriptionField")
                    .GetComponentInChildren<TMP_InputField>()
                    .text
            );
        }

        [Test]
        public void Validate_StoredInvalidNumber_BlocksSavingWithoutTrappingNavigation()
        {
            ContentPackEditorCatalog ships = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships");
            XDocument document = XDocument.Parse(ships.Document.Text);
            document
                .Root.Elements()
                .First()
                .Element("Components")
                .Element("Hyperdrive")
                .SetElementValue("Rating", "invalid");
            project.SetDocumentText(ships.Document, document.ToString());
            RenderForm();
            SelectRecord(
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Capital ships")
                    .Records.First()
            );

            RenderSection(ContentEditorContentSections.ComponentsSection);
            ContentPackEditorField rating = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First()
                .GetFields()
                .Single(field => field.MemberName == "Rating" && field.Value == "invalid");
            Assert.IsTrue(view.FocusField(rating));
            Assert.IsTrue(view.Commit());
            Assert.IsFalse(view.Validate());
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field =>
                        field.Field.MemberName == "Rating"
                        && field.Field.Container?.Name == "Hyperdrive"
                    )
                    .HasError
            );
        }

        [Test]
        public void Commit_CurrentValueErrorOnChoice_AllowsNavigationWithoutHidingTheError()
        {
            ContentPackEditorRecord fighter = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Starfighters")
                .Records.First();
            SelectRecord(fighter);
            ContentPackEditorField role = fighter.GetField("Role");

            Assert.IsTrue(view.FocusField(role, "Choose a listed value."));
            Assert.IsTrue(view.Commit());

            ContentEditorFieldView row = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "Role");
            Assert.IsTrue(row.HasError);
            Assert.IsFalse(row.HasRejectedDraft);
        }

        [Test]
        public void Render_SpecialForcesAllowedMissions_UsesASelectableMissionSet()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "SpecialForce"
                    && record.Element.Element("AllowedMissionTypeIDs") != null
                );
            SelectRecord(unit);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "AllowedMissionTypeIDs");

            Assert.Greater(field.GetComponentsInChildren<UICheckboxView>().Length, 1);
            Assert.IsEmpty(field.GetComponentsInChildren<TMP_InputField>());
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("Buildings")]
        [TestCase("Capital ships")]
        [TestCase("Starfighters")]
        public void Render_ManufacturingResearchRequirements_AppearWithProductionInsteadOfSkills(
            string catalogName
        )
        {
            SelectRecord(
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == catalogName)
                    .Records.First(record =>
                        !ContentEditorUnitArtworkLayout.IsHeadquartersIcon(record)
                    )
            );

            string[] headings = view.GetComponentsInChildren<TMP_Text>()
                .Select(text => text.text)
                .ToArray();
            Assert.Contains("Production", headings);
            Assert.IsFalse(headings.Contains("Skills"));
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field => field.Field.MemberName == "ResearchDifficulty")
            );
        }

        [TestCase(700)]
        [TestCase(1280)]
        public void Render_CapitalShipGeneral_UsesSharedCardsAndFitsItsFields(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            ship.Element.Elements("MaximumVelocity").Remove();
            ship.Element.Elements("TurnTimeSeconds").Remove();
            ship.Element.Add(
                XElement.Parse("<MaximumVelocity Z='3'/>"),
                XElement.Parse("<TurnTimeSeconds Yaw='5'/>")
            );
            SelectRecord(ship);
            Canvas.ForceUpdateCanvases();

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            CollectionAssert.IsSubsetOf(
                new[] { "DisplayName", "TypeID" },
                fields.Select(field => field.Field.MemberName)
            );
            ContentEditorFieldView[] movement = fields
                .Where(field =>
                    ContentPackEditorFieldMetadata.GetInspectorGroup(field.Field) == "Movement"
                )
                .ToArray();
            Assert.That(
                movement.Select(field => field.Field.MemberName),
                Is.EquivalentTo(new[] { "Maneuverability", "Z", "Yaw" })
            );
            Assert.IsFalse(
                fields.Any(field =>
                    ContentEditorContentSections.GetShipComponent(field.Field) != null
                )
            );
            Assert.That(
                fields.Select(field => FieldRect(field).xMax),
                Is.All.LessThanOrEqualTo(width)
            );
        }

        [Test]
        public void Render_HardpointFields_UsesTheModelForPlacementAndKeepsWeaponFields()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            ship.ShipHardpoints.ReplaceWith(
                XElement.Parse(
                    "<Hardpoints>"
                        + "<Hardpoint><Position X=\"0\" Y=\"0\" Z=\"1\"/><FacingDegrees>0</FacingDegrees>"
                        + "<Banks><Bank><WeaponType>Turbolaser</WeaponType><Range>19</Range></Bank></Banks></Hardpoint>"
                        + "<Hardpoint><Position X=\"1\" Y=\"0\" Z=\"0\"/><FacingDegrees>90</FacingDegrees>"
                        + "<Banks><Bank><WeaponType>Turbolaser</WeaponType><Range>27</Range><Projectile><Damage>6.6666666666666667</Damage></Projectile>"
                        + "</Bank></Banks></Hardpoint></Hardpoints>"
                )
            );
            SelectRecord(ship);
            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        ContentEditorContentSections.GetShipComponent(field.Field)?.Name
                        == nameof(Hardpoint)
                    )
            );

            RenderSection(ContentEditorContentSections.ComponentsSection);
            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.AreEqual(
                "19",
                fields.Single(field => field.Field.MemberName == "Range").Field.Value
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<RectTransform>()
                    .Any(rect => rect.name == "ModelViewport")
            );
            Assert.IsFalse(fields.Any(row => row.Field.MemberName is "X" or "Y" or "Z"));

            ContentPackEditorField facing = ship.GetFields()
                .Single(field => field.MemberName == "FacingDegrees" && field.Value == "90");
            Assert.IsTrue(view.FocusField(facing));
            fields = view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.AreEqual(
                "90",
                fields.Single(field => field.Field.MemberName == "FacingDegrees").Field.Value
            );
            Assert.That(fields.Select(field => field.Field.MemberName), Does.Not.Contain("Range"));
            OpenComponentPanel("BankPanel");
            fields = view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.AreEqual(
                "27",
                fields.Single(field => field.Field.MemberName == "Range").Field.Value
            );
            CollectionAssert.AreEqual(
                new[] { "Firing", "Projectile" },
                view.GetComponentsInChildren<TMP_Text>()
                    .Where(label => label.text is "Firing" or "Projectile")
                    .OrderByDescending(label => label.rectTransform.anchoredPosition.y)
                    .Select(label => label.text)
            );
            TMP_InputField damage = fields
                .Single(field => field.Field.MemberName == "Damage")
                .GetComponentInChildren<TMP_InputField>();
            Assert.AreEqual("6.6666666666666667", damage.text);
            Assert.GreaterOrEqual(
                damage.textViewport.rect.width,
                damage.textComponent.GetPreferredValues(damage.text).x
            );
        }

        [Test]
        public void Render_LowDetailModelPreview_ImportsIntoTheSharedModelPath()
        {
            var record = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            record.Element.SetElementValue("Model", null);
            record.Element.Add(
                XElement.Parse(
                    "<Model><LevelOfDetails><LevelOfDetail><Scene>Near</Scene></LevelOfDetail><LevelOfDetail><Scene>Middle</Scene><MaxScreenHeight>0.2</MaxScreenHeight></LevelOfDetail><LevelOfDetail><Scene>Far</Scene><MaxScreenHeight>0.1</MaxScreenHeight></LevelOfDetail></LevelOfDetails></Model>"
                )
            );
            SelectRecord(record);
            RenderSection(ContentEditorContentSections.ModelSection);
            TMP_Dropdown detail = view.GetComponentInChildren<CollectionEditorView>()
                .GetComponentInChildren<TMP_Dropdown>();
            CollectionAssert.AreEqual(
                new[] { "LOD 0 (Near)", "LOD 1 (Middle)", "LOD 2 (Far)" },
                detail.options.Select(option => option.text)
            );
            detail.value = 2;
            ContentPackEditorField requested = null;
            view.ImportRequested += field => requested = field;

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ChangeModel")
                .onClick.Invoke();

            Assert.AreEqual("Model", requested?.Container?.Name.LocalName);
            Assert.AreEqual("ModelPath", requested?.MemberName);
        }

        [Test]
        public void Render_ShipModel_ShowsBothTacticalBillboardsWithoutAnAssignedGlb()
        {
            OpenBillboards();

            foreach (
                string member in new[]
                {
                    nameof(ShipModel.BillboardImagePath),
                    nameof(ShipModel.ConstructionBillboardImagePath),
                }
            )
            {
                var field = view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(control => control.Field?.MemberName == member)
                    .Field;
                var preview = view.GetComponentsInChildren<RawImage>()
                    .Single(image =>
                        image.name.EndsWith($"Output-{member}-Entity", StringComparison.Ordinal)
                    );
                Assert.That(preview.texture, Is.Not.Null);
                Assert.That(
                    preview.texture,
                    Is.SameAs(assets.GetTexture(field.GetMediaAddress(field.Value)))
                );
            }
            Assert.That(
                view.GetComponentsInChildren<TMP_Dropdown>()
                    .Any(dropdown => dropdown.name == "CollectionSelection"),
                Is.False
            );
        }

        [Test]
        public void Render_BillboardAspectChanges_KeepsTheSameDropArea()
        {
            OpenBillboards();
            RawImage backing = BillboardBacking();
            RectInt before = UILayout.GetSourceRect(backing.rectTransform);
            var field = view.FindImageDropField(backing.gameObject);

            project.SetField(
                field,
                "Pack/Factions/Alliance/Strategy/UI/Combat/tactical-empty-panel"
            );
            RenderForm();

            Assert.That(
                UILayout.GetSourceRect(BillboardBacking().rectTransform),
                Is.EqualTo(before)
            );

            RawImage BillboardBacking() =>
                view.GetComponentsInChildren<RawImage>()
                    .Single(image =>
                        image.name.EndsWith(
                            "Output-BillboardImagePath-Backing",
                            StringComparison.Ordinal
                        )
                    );
        }

        [Test]
        public void Render_FighterModel_UsesTheSelectedSpriteDetail()
        {
            ContentPackEditorRecord fighter = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == nameof(Starfighter));
            ShipModel artwork = new()
            {
                LevelOfDetails = new()
                {
                    new() { SpritePaths = new() { "Pack/near" } },
                    new()
                    {
                        SpritePaths = new() { "Pack/far" },
                        MaxScreenHeight = 0.15f,
                    },
                },
            };
            XElement model = XElement.Parse(SerializationHelper.Serialize(artwork));
            model.Name = nameof(Starfighter.Model);
            fighter.Element.Elements(model.Name).Remove();
            fighter.Element.Add(model);
            SelectRecord(fighter);
            RenderSection(ContentEditorContentSections.ModelSection);
            TMP_Dropdown detail = view.GetComponentInChildren<CollectionEditorView>()
                .GetComponentInChildren<TMP_Dropdown>();
            var levels = model.Element(nameof(ShipModel.LevelOfDetails)).Elements().ToArray();
            Assert.AreEqual(levels.Length, detail.options.Count);
            for (int index = 0; index < levels.Length; index++)
            {
                detail.value = index;
                XElement paths = levels[index].Element(nameof(LevelOfDetail.SpritePaths));
                Assert.IsNotNull(paths);
                ContentEditorFieldView spriteField =
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Single(field =>
                            field.Field?.MemberName == nameof(LevelOfDetail.SpritePaths)
                        );
                Assert.AreSame(paths, spriteField.Field.XmlElement);
            }
        }

        [Test]
        public void Commit_NewShipLevel_KeepsTheEnteredMaximumScreenHeight()
        {
            var ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == nameof(Starfighter));
            ship.Element.Elements(nameof(Starfighter.Model)).Remove();
            ship.Element.Add(
                XElement.Parse(
                    "<Model><LevelOfDetails><LevelOfDetail><Scene>Near</Scene></LevelOfDetail>"
                        + "<LevelOfDetail /></LevelOfDetails></Model>"
                )
            );
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ModelSection);
            view.GetComponentInChildren<CollectionEditorView>()
                .GetComponentInChildren<TMP_Dropdown>()
                .value = 1;
            var input = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field?.MemberName == nameof(LevelOfDetail.MaxScreenHeight))
                .GetComponentInChildren<TMP_InputField>();
            input.text = "0.003";
            input.onEndEdit.Invoke(input.text);

            Assert.That(view.Commit(), Is.True);

            Assert.That(ship.ReadShipModel().LevelOfDetails[1].MaxScreenHeight, Is.EqualTo(0.003f));
        }

        [Test]
        public void Render_FourthShipLevel_AppendsEditableCutoffAndScene()
        {
            var ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            ship.Element.Elements("Model").Remove();
            ship.Element.Add(
                XElement.Parse(
                    "<Model><LevelOfDetails><LevelOfDetail><Scene>A</Scene></LevelOfDetail><LevelOfDetail><Scene>B</Scene><MaxScreenHeight>0.3</MaxScreenHeight></LevelOfDetail><LevelOfDetail><Scene>C</Scene><MaxScreenHeight>0.1</MaxScreenHeight></LevelOfDetail></LevelOfDetails></Model>"
                )
            );
            view.CollectionAddRequested += (collection, entry) =>
            {
                project.AddCollectionEntry(collection, entry);
                view.Refresh();
            };
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ModelSection);
            var picker = view.GetComponentInChildren<CollectionEditorView>();
            picker
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Add level")
                .onClick.Invoke();
            var fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(control => control.Field)
                .Where(field => field?.ContainerType == typeof(LevelOfDetail))
                .ToArray();
            project.SetField(
                fields.Single(field => field.MemberName == nameof(LevelOfDetail.Scene)),
                "Distant"
            );
            project.SetField(
                fields.Single(field => field.MemberName == nameof(LevelOfDetail.MaxScreenHeight)),
                "0.025"
            );
            XElement levels = ship.Element.Element("Model").Element("LevelOfDetails");
            Assert.AreEqual(
                "Distant",
                levels.Elements("LevelOfDetail").Last().Element("Scene").Value
            );
            ShipModel model = ship.ReadShipModel();
            CollectionAssert.AreEqual(
                new[] { "A", "B", "C", "Distant" },
                model.LevelOfDetails.Select(level => level.Scene)
            );
            Assert.AreEqual(0.025f, model.LevelOfDetails[3].MaxScreenHeight);
        }

        [UnityTest]
        public IEnumerator Render_ShipPreviewChangesDetail_LoadsTheNamedGlbScene()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            Rebellion.Tests.Content.ContentModelCacheTests.WriteTexturedDetails(
                folder,
                2,
                "Distant"
            );
            assets = new ContentAssets(
                new ContentFileResolver(
                    TestContent.Pack.ContentRootPath,
                    folder,
                    fallbackPackRootPaths: new[] { TestContent.Pack.PackRootPath }
                )
            );
            ship.Element.Elements("Model").Remove();
            ship.Element.Add(
                XElement.Parse(
                    "<Model><ModelPath>Pack/triangle</ModelPath><LevelOfDetails><LevelOfDetail><Scene>Near</Scene></LevelOfDetail><LevelOfDetail><Scene>Middle</Scene><MaxScreenHeight>0.15</MaxScreenHeight></LevelOfDetail><LevelOfDetail><Scene>Far</Scene><MaxScreenHeight>0.05</MaxScreenHeight></LevelOfDetail><LevelOfDetail><Scene>Distant</Scene><MaxScreenHeight>0.01</MaxScreenHeight></LevelOfDetail></LevelOfDetails></Model>"
                )
            );

            ContentEditorShipModelPreview preview =
                view.GetComponentInChildren<ContentEditorShipModelPreview>(true);
            Camera camera = view.GetComponentInChildren<Camera>(true);

            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ModelSection);
            float deadline = Time.realtimeSinceStartup + 8f;
            while (
                preview.Texture == null
                && !preview.LoadFailed
                && Time.realtimeSinceStartup < deadline
            )
                yield return null;
            Assert.IsNotNull(preview.Texture);
            Assert.AreEqual(
                "DetailNode0",
                camera.transform.parent.GetComponentsInChildren<MeshFilter>(true).Single().name
            );

            view.GetComponentInChildren<CollectionEditorView>()
                .GetComponentInChildren<TMP_Dropdown>()
                .value = 3;
            deadline = Time.realtimeSinceStartup + 8f;
            while (
                preview.Texture == null
                && !preview.LoadFailed
                && Time.realtimeSinceStartup < deadline
            )
                yield return null;
            Assert.IsNotNull(preview.Texture);
            Assert.AreEqual(
                "DetailNode3",
                camera.transform.parent.GetComponentsInChildren<MeshFilter>(true).Single().name
            );
            Assert.AreEqual("Pack/triangle", ship.GetShipModelPath().Value);
        }

        [TestCase(1250, true)]
        [TestCase(620, false)]
        public void Render_Hardpoints_KeepsTheViewerFixedWhileWeaponSettingsScroll(
            int width,
            bool beside
        )
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 690);
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            SelectRecord(ship);
            ScrollAreaLayout fields = view.GetComponent<ScrollAreaLayout>();
            float ordinaryWidth = fields.ScrollArea.ViewportWidth;
            RenderSection(ContentEditorContentSections.ComponentsSection);
            ContentEditorCardView model = view.GetComponentsInChildren<ContentEditorCardView>()
                .Single(card => card.name == "ModelCard");
            Assert.AreSame(fields.transform, model.transform.parent);
            RectInt card = UILayout.GetSourceRect(model.RectTransform);
            RectInt settings = UILayout.GetSourceRect(fields.ScrollArea.ScrollRoot);
            if (beside)
                Assert.That(settings.xMin, Is.GreaterThan(card.xMax));
            else
                Assert.That(settings.yMin, Is.GreaterThan(card.yMax));

            Vector2 initial = model.RectTransform.anchoredPosition;
            fields.ScrollArea.AlignContentTop(200f);
            Assert.AreEqual(initial, model.RectTransform.anchoredPosition);

            RenderSection("General");
            Assert.AreSame(fields.ScrollArea.ContentRoot, model.transform.parent);
            Assert.That(fields.ScrollArea.ViewportWidth, Is.EqualTo(ordinaryWidth).Within(0.1f));
        }

        [Test]
        public void Render_Hardpoints_NarrowerWorkspaceShrinksModelAndKeepsArcControls()
        {
            RectTransform form = (RectTransform)view.transform;
            form.sizeDelta = new Vector2(1250, 690);
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);
            RectTransform model = view.GetComponentsInChildren<RectTransform>()
                .Single(rect => rect.name == "ModelViewport");
            float wideArea = model.rect.width * model.rect.height;

            form.sizeDelta = new Vector2(700, 690);
            view.Refresh();
            Canvas.ForceUpdateCanvases();

            Assert.That(model.rect.width * model.rect.height, Is.LessThan(wideArea));
            OpenComponentPanel("ArcPanel");
            var arcEditor = view.GetComponentsInChildren<ContentEditorFiringArc>().Single();
            Assert.IsEmpty(arcEditor.GetComponentsInChildren<TMP_InputField>());
            Assert.That(
                arcEditor.GetComponentsInChildren<Button>().Select(button => button.name),
                Has.Member("AddFireArc")
            );
            UIComponentTestHelper.InvokeLifecycle(arcEditor, "Awake");
            arcEditor
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "FiringArcOptions")
                .onClick.Invoke();
            Assert.That(arcEditor.GetComponentsInChildren<TMP_InputField>(), Has.Length.EqualTo(4));
            OpenComponentPanel("MountPanel");
            Assert.That(
                view.GetComponentsInChildren<CollectionEditorView>(),
                Has.Length.EqualTo(1)
            );
            OpenComponentPanel("BankPanel");
            Assert.That(
                view.GetComponentsInChildren<CollectionEditorView>(),
                Has.Length.EqualTo(1)
            );
        }

        [TestCase(850, 0.8f)]
        [TestCase(1050, 0.8f)]
        [TestCase(1050, 0.65f)]
        public void Render_Hardpoints_EditorZoomOutShrinksThePreview(int width, float zoom)
        {
            RectTransform form = (RectTransform)view.transform;
            Vector2 window = new(width, 690);
            form.sizeDelta = window;
            SelectRecord(
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Capital ships")
                    .Records.First()
            );
            RenderSection(ContentEditorContentSections.ComponentsSection);
            RectTransform model = view.GetComponentsInChildren<RectTransform>()
                .Single(rect => rect.name == "ModelViewport");
            Vector2 original = model.rect.size;

            form.parent.localScale = Vector3.one * zoom;
            form.sizeDelta = window / zoom;
            view.Refresh();
            Canvas.ForceUpdateCanvases();

            Assert.That(model.rect.width * zoom, Is.LessThan(original.x));
            Assert.That(model.rect.height * zoom, Is.LessThan(original.y));
            if (width >= 870)
                Assert.That(model.rect.width * zoom, Is.GreaterThan(width / 2f));
        }

        [Test]
        public void Render_Hardpoints_SmallDisplayKeepsTheInspectorReadableThenStacksIt()
        {
            RectTransform form = (RectTransform)view.transform;
            form.sizeDelta = new Vector2(1240, 760);
            var canvas = form.GetComponentInParent<Canvas>().rootCanvas;
            canvas.scaleFactor = 0.56f;
            SelectRecord(
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Capital ships")
                    .Records.First()
            );
            RenderSection(ContentEditorContentSections.ComponentsSection);
            ScrollAreaLayout fields = view.GetComponent<ScrollAreaLayout>();
            var model = view.GetComponentsInChildren<ContentEditorCardView>()
                .Single(card => card.name == "ModelCard");
            RectInt viewer = UILayout.GetSourceRect(model.RectTransform);
            RectInt inspector = UILayout.GetSourceRect(fields.ScrollArea.ScrollRoot);
            Assert.That(inspector.xMin, Is.GreaterThan(viewer.xMax));
            Assert.That(inspector.width * canvas.scaleFactor, Is.GreaterThanOrEqualTo(224f));

            canvas.scaleFactor = 0.42f;
            view.Refresh();
            Canvas.ForceUpdateCanvases();
            viewer = UILayout.GetSourceRect(model.RectTransform);
            inspector = UILayout.GetSourceRect(fields.ScrollArea.ScrollRoot);
            Assert.That(inspector.yMin, Is.GreaterThan(viewer.yMax));
        }

        [Test]
        public void Render_Hardpoints_FullElevationAndOriginalAreDirectUndoableActions()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            XElement mount = ship.GetShipHardpoints().First();
            project.SetHardpointFiringArc(
                ship,
                mount,
                new[]
                {
                    new FiringArcSector
                    {
                        StartDegrees = 260,
                        SweepDegrees = 120,
                        MinElevationDegrees = -20,
                        MaxElevationDegrees = 30,
                    },
                    new FiringArcSector { Mode = FiringArcMode.Blocked, SweepDegrees = 8 },
                }
            );
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);
            view.HardpointArcSubmitted += (record, selected, coverage) =>
            {
                project.SetHardpointFiringArc(record, selected, coverage);
                view.Refresh();
            };
            OpenComponentPanel("ArcPanel");
            var editor = view.GetComponentsInChildren<ContentEditorFiringArc>().Single();
            UIComponentTestHelper.InvokeLifecycle(editor, "Awake");

            Click("FullElevation");
            List<FiringArcSector> arcs = ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .Single(item => item.Element == mount)
                .Component.FiringArcs;
            Assert.That(arcs, Has.Count.EqualTo(2));
            Assert.That(arcs[0].StartDegrees, Is.EqualTo(260));
            Assert.That(arcs[0].SweepDegrees, Is.EqualTo(120));
            Assert.That(arcs[0].MinElevationDegrees, Is.EqualTo(-90));
            Assert.That(arcs[0].MaxElevationDegrees, Is.EqualTo(90));
            Assert.That(arcs[1].Mode, Is.EqualTo(FiringArcMode.Blocked));

            Click("ResetFiringArc");
            Hardpoint restored = ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .Single(item => item.Element == mount)
                .Component;
            Assert.IsNull(mount.Element("FiringArcs"));
            Assert.IsFalse(restored.HasCustomFiringArc);
            Assert.IsTrue(project.Undo());

            void Click(string name) =>
                editor
                    .GetComponentsInChildren<Button>()
                    .Single(button => button.name == name)
                    .onClick.Invoke();
        }

        [Test]
        public void Commit_HardpointAngleDraft_OpensAfterTheRangeDraftIsAccepted()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            XElement mount = ship.GetShipHardpoints().First();
            project.SetHardpointFiringArc(ship, mount, null);
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);
            view.HardpointArcSubmitted += (record, selected, coverage) =>
            {
                project.SetHardpointFiringArc(record, selected, coverage);
                view.Refresh();
            };
            TMP_InputField range = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "Range")
                .GetComponentInChildren<TMP_InputField>();
            string validRange = range.text;
            range.SetTextWithoutNotify("bad range");
            OpenComponentPanel("ArcPanel");
            Assert.IsNull(mount.Element("FiringArcs"));
            Assert.IsNull(view.GetComponentInChildren<ContentEditorFiringArc>());

            range.SetTextWithoutNotify(validRange);
            OpenComponentPanel("ArcPanel");
            var editor = view.GetComponentsInChildren<ContentEditorFiringArc>().Single();
            UIComponentTestHelper.InvokeLifecycle(editor, "Awake");
            Click("AddFireArc");
            Assert.That(mount.Element("FiringArcs").Elements("Arc").Count(), Is.EqualTo(2));
            Click("FiringArcOptions");
            TMP_InputField top = editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.transform.parent.name == "Top");
            top.SetTextWithoutNotify("42.5");
            view.Refresh(rebind: false);
            Assert.That(top.text, Is.EqualTo("42.5"));
            Assert.IsTrue(view.Commit());
            Hardpoint saved = ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .Single(item => item.Element == mount)
                .Component;
            Assert.That(saved.FiringArcs[1].MaxElevationDegrees, Is.EqualTo(42.5));

            void Click(string name) =>
                editor
                    .GetComponentsInChildren<Button>()
                    .Single(button => button.name == name)
                    .onClick.Invoke();
        }

        /// <summary>
        /// Clicks a panel switch in the component inspector.
        /// </summary>
        /// <param name="name">The panel button's object name.</param>
        private void OpenComponentPanel(string name) =>
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == name)
                .onClick.Invoke();

        [TestCase("Submit")]
        [TestCase("Double click")]
        [TestCase("Play")]
        public void Render_InlineWeaponSoundActivation_RequestsOnePreview(string gesture)
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip" && record.GetShipHardpoints().Any());
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);
            ContentEditorAudioRowView row =
                view.GetComponentsInChildren<ContentEditorAudioRowView>().First();
            string path = Path.Combine(folder, "sample.wav");
            File.WriteAllText(path, "recording");
            ContentEditorAudioEdits.Import(project, row.Clip, path, true);
            view.Refresh();
            row = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .First(item => item.Clip.FilePath != null);
            int requests = 0;
            view.AudioLibrary.Requested += (clip, action) =>
            {
                if (clip == row.Clip && action == ContentEditorAudioAction.Preview)
                    requests++;
            };

            if (gesture == "Submit")
                row.OnSubmit(new BaseEventData(EventSystem.current));
            else if (gesture == "Double click")
                row.OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                        clickCount = 2,
                    }
                );
            else
                row.transform.Find("Play").GetComponent<Button>().onClick.Invoke();

            Assert.That(requests, Is.EqualTo(1));
        }

        [TestCase(1440, 900)]
        [TestCase(940, 710)]
        [TestCase(640, 650)]
        public void Render_ShipComponentPanels_GiveCommandsRoomAtEachWidth(int width, int height)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, height);
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip" && record.GetShipHardpoints().Any());
            XElement mount = ship.GetShipHardpoints().First();
            project.SetHardpointFiringArc(
                ship,
                mount,
                new[]
                {
                    new FiringArcSector
                    {
                        StartDegrees = 240,
                        SweepDegrees = 95,
                        MinElevationDegrees = -22,
                        MaxElevationDegrees = 31,
                    },
                    new FiringArcSector
                    {
                        Mode = FiringArcMode.Blocked,
                        StartDegrees = 250,
                        SweepDegrees = 14,
                    },
                }
            );
            SelectRecord(ship);
            RenderSection(ContentEditorContentSections.ComponentsSection);
            Canvas.ForceUpdateCanvases();
            CollectionEditorView bankPicker = view.GetComponentsInChildren<CollectionEditorView>()
                .Single();
            RectInt heading = UILayout.GetSourceRect(
                bankPicker
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "Heading")
                    .rectTransform
            );
            RectInt dropdown = UILayout.GetSourceRect(
                (RectTransform)bankPicker.GetComponentInChildren<TMP_Dropdown>().transform
            );
            Assert.That(heading.yMax, Is.LessThan(dropdown.yMin));
            Assert.IsNotNull(bankPicker.GetComponentInChildren<HelpTooltipView>());
            var soundRows = view.GetComponentsInChildren<ContentEditorAudioRowView>();
            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(WeaponBank.FiringSoundPaths),
                    nameof(ProjectileData.ShieldImpactSoundPaths),
                    nameof(ProjectileData.HullImpactSoundPaths),
                },
                soundRows.Select(row => row.Clip.Field.MemberName).Distinct()
            );
            foreach (ContentEditorAudioRowView row in soundRows)
            {
                Assert.IsNotNull(
                    row.GetComponentInChildren<HelpTooltipView>(),
                    row.Clip.Field.MemberName
                );
                Assert.IsNotNull(row.transform.Find("Replace"));
            }
            var color = view.GetComponentInChildren<ContentEditorColorPickerView>();
            Assert.IsNotNull(color.GetComponentInChildren<HelpTooltipView>());
            RectInt wheel = UILayout.GetSourceRect(
                (RectTransform)color.GetComponentInChildren<ContentEditorColorWheel>().transform
            );
            RectInt hex = UILayout.GetSourceRect(
                (RectTransform)color.GetComponentInChildren<TMP_InputField>().transform
            );
            Assert.IsFalse(wheel.Overlaps(hex));
            CheckButtonText(
                "BankPanel",
                "ArcPanel",
                "MountPanel",
                "RemoveShipComponent",
                "AddShipComponent",
                "Add",
                "Delete"
            );

            OpenComponentPanel("ArcPanel");
            var arc = view.GetComponentInChildren<ContentEditorFiringArc>();
            UIComponentTestHelper.InvokeLifecycle(arc, "Awake");
            CheckButtonText(
                "FiringArcOptions",
                "AddFireArc",
                "AddBlockedArc",
                "RemoveFiringArc",
                "ResetFiringArc",
                "FullElevation"
            );
            arc.GetComponentsInChildren<Button>()
                .Single(button => button.name == "FiringArcOptions")
                .onClick.Invoke();
            Assert.That(arc.GetComponentsInChildren<TMP_InputField>(), Has.Length.EqualTo(4));
            Assert.That(arc.GetComponentsInChildren<HelpTooltipView>(), Has.Length.EqualTo(5));
            CheckButtonText(
                "FiringArcOptions",
                "AddFireArc",
                "AddBlockedArc",
                "RemoveFiringArc",
                "ResetFiringArc",
                "FullElevation"
            );

            OpenComponentPanel("MountPanel");
            Assert.That(
                view.GetComponentsInChildren<CollectionEditorView>().Single().name,
                Is.EqualTo("ComponentAttachment")
            );
            CheckButtonText("RemoveShipComponent", "AddShipComponent");

            void CheckButtonText(params string[] names)
            {
                Canvas.ForceUpdateCanvases();
                foreach (string name in names)
                {
                    Button button = view.GetComponentsInChildren<Button>()
                        .Single(control => control.name == name);
                    TMP_Text caption = button.GetComponentInChildren<TMP_Text>();
                    caption.ForceMeshUpdate();
                    Assert.That(
                        caption.GetPreferredValues().x,
                        Is.LessThanOrEqualTo(caption.rectTransform.rect.width + 1),
                        $"{width} × {height}: {caption.text}"
                    );
                }
            }
        }

        [Test]
        public void Render_NewTrait_ShowsFirstModifier()
        {
            ContentPackEditorRecord trait = project.AddTrait(
                project.GetCatalogs().Single(catalog => catalog.CanAddTrait)
            );

            SelectRecord(trait);

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.IsTrue(fields.Any(field => field.Field?.MemberName == "DisplayName"));
            Assert.IsTrue(fields.Any(field => field.Field?.MemberName == "Description"));
            ContentPackEditorField icon = fields
                .Single(field => field.Field?.MemberName == "DisplayImagePath")
                .Field;
            Assert.AreEqual("Identity", ContentPackEditorFieldMetadata.GetInspectorGroup(icon));
            Assert.AreEqual(ContentPackEditorMediaType.Image, icon.MediaType);
            Assert.AreEqual(
                "Leadership",
                fields.Single(field => field.Field.MemberName == "Stat").Field.Value
            );
            Assert.AreEqual(
                "0",
                fields.Single(field => field.Field.MemberName == "Amount").Field.Value
            );
            Assert.IsFalse(fields.Any(field => field.Field.MemberName == "Percent"));
            Assert.AreEqual(
                0,
                view.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(dropdown => dropdown.name == "ModifierType")
                    .value
            );
        }

        [Test]
        public void Render_TraitIdentity_ShowsTheAuthoredNameAndImage()
        {
            project = ContentEditorTestData.CreateLoadableProject(Path.Combine(folder, "Content"));
            ContentPackEditorRecord trait = project.AddTrait(
                project.GetCatalogs().Single(catalog => catalog.CanAddTrait)
            );
            const string address = "Pack/Shared/Artwork/trait.png";
            string artwork = Path.Combine(project.PackRootPath, "Shared", "Artwork");
            Directory.CreateDirectory(artwork);
            Texture2D icon = new(2, 2, TextureFormat.RGBA32, false);
            icon.SetPixels32(new Color32[] { Color.white, Color.clear, Color.white, Color.white });
            icon.Apply();
            File.WriteAllBytes(Path.Combine(artwork, "trait.png"), icon.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(icon);
            project.SetField(trait.GetField("DisplayName"), "Seat Of Power");
            project.SetField(trait.GetField("DisplayImagePath"), address);
            assets = new ContentAssets(project.CreateResolver());

            SelectRecord(trait);

            Assert.AreEqual("Seat Of Power", selectedRecord.Name);
            Assert.AreEqual("Seat Of Power", project.GetTraitOptions()[trait.ID]);
            ContentEditorFieldView name = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "DisplayName");
            TMP_Text label = name.transform.Find("Label").GetComponent<TMP_Text>();
            Canvas.ForceUpdateCanvases();
            Assert.That(
                label.rectTransform.rect.width,
                Is.GreaterThanOrEqualTo(label.GetPreferredValues(label.text).x)
            );
            Texture2D texture = assets.GetSmoothTexture(address);
            Assert.IsNotNull(texture);
            Assert.That(
                view.GetComponentsInChildren<RawImage>()
                    .Count(image => image.enabled && image.texture == texture),
                Is.EqualTo(1)
            );
        }

        [Test]
        public void Render_TraitModifier_ShowsStatAndSignedAdjustmentsWithoutAuthoringDefaults()
        {
            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Trait");
            project.SetXml(
                ContentEditorXmlScope.Create(trait, null).Single(),
                "<Trait ID=\""
                    + trait.ID
                    + "\"><Modifiers><Modifier Stat=\"Combat\" Percent=\"-25\"/></Modifiers></Trait>"
            );
            trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "Trait" && record.ID == trait.ID);

            SelectRecord(trait);

            ContentEditorFieldView[] controls =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            ContentEditorFieldView stat = controls.Single(control =>
                control.Field.MemberName == "Stat"
            );
            TMP_Dropdown statPicker = stat.GetComponentInChildren<TMP_Dropdown>();
            Assert.IsNotNull(statPicker);
            Assert.IsFalse(statPicker.options.Any(option => option.text == "None"));
            Assert.AreEqual(
                "-25",
                controls.Single(control => control.Field.MemberName == "Percent").Field.Value
            );
            Assert.IsFalse(controls.Any(control => control.Field.MemberName == "Amount"));
            Assert.AreEqual(
                1,
                view.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(dropdown => dropdown.name == "ModifierType")
                    .value
            );
            Assert.IsNull(
                trait.Element.Element("Modifiers").Element("Modifier").Attribute("Amount")
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>().Any(text => text.text == "Add modifier")
            );
        }

        [TestCase("Escape chance", "EscapeChance")]
        [TestCase("Capture evasion chance", "CaptureEvasionChance")]
        [TestCase("Officer mission success chance", "OfficerMissionSuccessChance")]
        [TestCase("Mission foil chance", "MissionFoilChance")]
        public void Render_TraitChanceStat_WritesTheSelectedStatID(string label, string statID)
        {
            ContentPackEditorRecord trait = project.AddTrait(
                project.GetCatalogs().Single(catalog => catalog.CanAddTrait)
            );
            SelectRecord(trait);
            TMP_Dropdown picker = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "Stat")
                .GetComponentInChildren<TMP_Dropdown>();
            int index = picker.options.FindIndex(option => option.text == label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));

            picker.value = index;

            Assert.AreEqual(
                statID,
                (string)trait.Element.Element("Modifiers").Element("Modifier").Attribute("Stat")
            );
        }

        [TestCase("0")]
        [TestCase("-10")]
        public void Render_TraitModifierType_PreservesValueAndSupportsUndo(string value)
        {
            ContentPackEditorRecord trait = project.AddTrait(
                project.GetCatalogs().Single(catalog => catalog.CanAddTrait)
            );
            SelectRecord(trait);
            TMP_InputField input = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "Amount")
                .GetComponentInChildren<TMP_InputField>();
            input.text = value;
            input.onEndEdit.Invoke(value);
            TMP_Dropdown type = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "ModifierType");

            type.value = 1;

            ContentEditorFieldView changed = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "Percent");
            Assert.AreEqual(value, changed.Field.Value);
            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field => field.Field.MemberName == "Amount")
            );
            Assert.IsNull(
                trait.Element.Element("Modifiers").Element("Modifier").Attribute("Amount")
            );
            Assert.IsTrue(project.Undo());
            RenderForm();
            Assert.AreEqual(
                value,
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field.MemberName == "Amount")
                    .Field.Value
            );
        }

        [Test]
        public void Render_TraitModifierType_InvalidDraftPreventsSwitching()
        {
            ContentPackEditorRecord trait = project.AddTrait(
                project.GetCatalogs().Single(catalog => catalog.CanAddTrait)
            );
            SelectRecord(trait);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "Amount");
            TMP_InputField input = field.GetComponentInChildren<TMP_InputField>();
            input.text = "invalid";
            input.onEndEdit.Invoke(input.text);
            TMP_Dropdown type = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "ModifierType");

            type.value = 1;

            Assert.AreEqual(0, type.value);
            Assert.AreEqual("invalid", input.text);
            Assert.IsTrue(field.HasError);
            Assert.IsNull(
                trait.Element.Element("Modifiers").Element("Modifier").Attribute("Percent")
            );
        }

        [Test]
        public void Render_TraitModifiers_ShowsEveryEntry()
        {
            ContentPackEditorRecord trait = CreateTraitWithTwoModifiers();

            SelectRecord(trait);

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            CollectionAssert.AreEqual(
                new[] { "Combat", "Diplomacy" },
                fields
                    .Where(field => field.Field.MemberName == "Stat")
                    .Select(field => field.Field.Value)
            );
            Assert.AreEqual(2, fields.Count(field => field.Field.MemberName == "Amount"));
            Assert.AreEqual(0, fields.Count(field => field.Field.MemberName == "Percent"));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void Render_TraitModifiers_EditingRowChangesOnlyThatEntry(int index)
        {
            ContentPackEditorRecord trait = CreateTraitWithTwoModifiers();
            SelectRecord(trait);
            ContentEditorFieldView amount = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Where(field => field.Field.MemberName == "Amount")
                .ElementAt(index);
            TMP_InputField input = amount.GetComponentInChildren<TMP_InputField>();

            input.text = "17";
            input.onEndEdit.Invoke(input.text);

            XElement[] entries = trait.Element.Element("Modifiers").Elements().ToArray();
            Assert.AreEqual("17", (string)entries[index].Attribute("Amount"));
            Assert.AreEqual(
                index == 0 ? "-5" : "10",
                (string)entries[1 - index].Attribute("Amount")
            );
        }

        [Test]
        public void Render_TraitModifierDraft_ResizePreservesEachRow()
        {
            SelectRecord(CreateTraitWithTwoModifiers());
            ContentEditorFieldView[] amounts =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(field => field.Field.MemberName == "Amount")
                    .ToArray();
            TMP_InputField input = amounts[1].GetComponentInChildren<TMP_InputField>();
            input.text = "invalid";
            input.onEndEdit.Invoke(input.text);
            ((RectTransform)view.transform).sizeDelta = new Vector2(650, 900);
            Canvas.ForceUpdateCanvases();

            view.Render(project, assets, selectedRecord, null, "General", false);

            Assert.AreEqual("invalid", input.text);
            Assert.IsTrue(amounts[1].HasError);
            Assert.AreEqual("10", amounts[0].GetComponentInChildren<TMP_InputField>().text);
        }

        [Test]
        public void Render_TraitWithoutModifiers_DoesNotAuthorAnEmptyCollection()
        {
            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Trait");
            string id = trait.ID;
            project.SetXml(
                ContentEditorXmlScope.Create(trait, null).Single(),
                "<Trait ID=\"" + id + "\"/>"
            );
            trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "Trait" && record.ID == id);
            string before = trait.Catalog.Document.Text;

            SelectRecord(trait);

            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(control => control.Field.MemberName == "Stat")
            );
            Assert.AreEqual(before, trait.Catalog.Document.Text);
            Assert.IsNull(trait.Element.Element("Modifiers"));
        }

        [Test]
        public void Render_NonTravelTraitModifier_HidesTravelScope()
        {
            SelectRecord(CreateTraitWithTwoModifiers());

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();

            Assert.IsFalse(fields.Any(field => field.Field.MemberName == "Scope"));
        }

        [TestCase(800)]
        [TestCase(650)]
        public void Render_TravelTraitModifier_FitsTheScopeOptions(int width)
        {
            ContentPackEditorRecord trait = CreateTraitWithTwoModifiers();
            XElement modifier = trait.Element.Element("Modifiers").Elements("Modifier").First();
            modifier.SetAttributeValue("Stat", nameof(OfficerTraitStat.PersonnelTravelTime));
            modifier.SetAttributeValue("Scope", nameof(OfficerTraitModifierScope.Group));
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();

            SelectRecord(trait);
            Canvas.ForceUpdateCanvases();

            TMP_Dropdown scope = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "Scope")
                .GetComponentInChildren<TMP_Dropdown>();
            Assert.That(
                scope.captionText.rectTransform.rect.width,
                Is.GreaterThanOrEqualTo(
                    scope.options.Max(option => scope.captionText.GetPreferredValues(option.text).x)
                )
            );
        }

        [Test]
        public void Render_NonTravelTraitModifierWithGroupScope_ShowsScopeForCorrection()
        {
            ContentPackEditorRecord trait = CreateTraitWithTwoModifiers();
            trait
                .Element.Element("Modifiers")
                .Elements("Modifier")
                .First()
                .SetAttributeValue("Scope", "Group");

            SelectRecord(trait);

            Assert.AreEqual(
                "Group",
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field.MemberName == "Scope")
                    .Field.Value
            );
        }

        [Test]
        public void Render_GroupTravelModifier_ShowsScopeWithoutChangingTheDocument()
        {
            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Trait");
            string id = trait.ID;
            project.SetXml(
                ContentEditorXmlScope.Create(trait, null).Single(),
                $"<Trait ID=\"{id}\"><Modifiers>"
                    + "<Modifier Stat=\"PersonnelTravelTime\" Percent=\"-50\" Scope=\"Group\"/>"
                    + "</Modifiers></Trait>"
            );
            trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "Trait" && record.ID == id);
            string before = trait.Catalog.Document.Text;

            SelectRecord(trait);

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.AreEqual(
                "PersonnelTravelTime",
                fields.Single(field => field.Field.MemberName == "Stat").Field.Value
            );
            Assert.AreEqual(
                "-50",
                fields.Single(field => field.Field.MemberName == "Percent").Field.Value
            );
            ContentEditorFieldView scope = fields.Single(field =>
                field.Field.MemberName == "Scope"
            );
            Assert.AreEqual("Group", scope.Field.Value);
            CollectionAssert.AreEqual(
                new[] { "This officer", "Officer group" },
                scope
                    .GetComponentInChildren<TMP_Dropdown>()
                    .options.Select(option => option.text)
                    .ToArray()
            );
            Assert.AreEqual(before, trait.Catalog.Document.Text);
        }

        [Test]
        public void Render_FactionReferences_UseNamesAndStoreTheSelectedIdentity()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "HQInstanceID");
            var options = project.GetReferenceOptions(field.Field).ToArray();
            TMP_Dropdown selector = field.GetComponentInChildren<TMP_Dropdown>();
            CollectionAssert.AreEqual(
                options.Select(option => option.Value),
                selector.options.Select(option => option.text)
            );
            int index = Array.FindIndex(
                options,
                option => option.Key != field.Field.Value && option.Key.Length > 0
            );

            selector.value = index;

            Assert.AreEqual(options[index].Key, field.Field.Value);
            Assert.IsTrue(project.IsDirty);
        }

        [Test]
        public void Render_InvalidDraft_RevertRestoresTheAcceptedValueWithoutChangingHistory()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "TypeID");
            string accepted = field.Field.Value;
            TMP_InputField input = field.GetComponentInChildren<TMP_InputField>();
            input.text = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records[1]
                .ID;
            input.onEndEdit.Invoke(input.text);
            Assert.IsTrue(field.HasError);

            field
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "Revert")
                .onClick.Invoke();

            Assert.AreEqual(accepted, input.text);
            Assert.IsFalse(field.HasError);
            Assert.IsTrue(view.Commit());
            Assert.IsFalse(project.IsDirty);
            Assert.IsFalse(project.Undo());
        }

        [Test]
        public void Render_StartingMessages_SelectingAnEntryDoesNotDuplicateOrEditOtherMessages()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Messages");
            ContentEditorMessageRowView[] rows =
                view.GetComponentsInChildren<ContentEditorMessageRowView>();
            Assert.Greater(rows.Length, 1);
            string title = rows[1].Message.Element("Title").Value;

            rows[1]
                .OnPointerDown(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );

            ContentEditorFieldView[] titles = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Where(control => control.Field.MemberName == "Title")
                .ToArray();
            Assert.That(titles.Length, Is.EqualTo(1));
            Assert.That(titles[0].Field.Value, Is.EqualTo(title));
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void Render_InterfaceScope_ShowsOnlyTheSelectedThemesFields()
        {
            ConfigureMessageTheme("Alliance");
            ConfigureMessageTheme("Empire");
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );
            TMP_Dropdown scope = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope");
            foreach (string faction in new[] { "Alliance", "Empire" })
            {
                scope.value = scope.options.FindIndex(option => option.text == faction);
                ContentPackEditorRecord theme = navigation
                    .Find("factions/" + faction)
                    .RelatedRecords.Single(record => record.Kind == nameof(FactionTheme));
                ContentEditorFieldView[] fields =
                    view.GetComponentsInChildren<ContentEditorFieldView>();
                Assert.That(fields, Is.Not.Empty);
                Assert.That(fields.All(field => field.Field.Record.Key == theme.Key), Is.True);
                Assert.That(
                    view.GetComponentsInChildren<TMP_Text>()
                        .Any(text =>
                            text.text.StartsWith(
                                "Changes apply only to " + faction + ".",
                                StringComparison.Ordinal
                            )
                        ),
                    Is.True
                );
            }
        }

        [TestCase(434)]
        [TestCase(1200)]
        public void Render_InterfaceScope_PreservesThePanelAndMatchingControlAcrossReorderedThemes(
            int width
        )
        {
            ConfigureMessageTheme("Alliance");
            ContentEditorTreeNode empire = ConfigureMessageTheme("Empire");
            ContentPackEditorRecord theme = empire.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            XDocument document = XDocument.Parse(theme.Catalog.Document.Text);
            XElement images = document.Descendants("DetailImages").Single();
            images.ReplaceNodes(images.Elements().Reverse().ToArray());
            project.SetDocumentText(theme.Catalog.Document, document.ToString());
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            view.SetInterfaceScope(
                navigation
                    .Find("factions/Alliance")
                    .RelatedRecords.Single(record => record.Kind == nameof(FactionTheme))
                    .Key
            );
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>(true)
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Ships arrived");
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            panels.value = panels.options.FindIndex(option => option.text == "Artwork only");
            if (width < 760)
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "InterfacePane")
                    .onClick.Invoke();
            TMP_Dropdown scope = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope");

            scope.value = scope.options.FindIndex(option => option.text == "Empire");

            Assert.That(panels.captionText.text, Is.EqualTo("Artwork only"));
            Assert.That(elements.captionText.text, Is.EqualTo("Ships arrived"));
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "ImagePath");
            Assert.That(field.Field.Record.Key, Is.EqualTo(theme.Key));
            Assert.That(
                field.Field.XmlElement.Parent.Element("Key").Value,
                Is.EqualTo("ships_arrived")
            );
            Assert.That(
                view.transform.Find("InterfaceWorkspace/Canvas").gameObject.activeSelf,
                Is.EqualTo(width >= 760)
            );
        }

        [Test]
        public void Render_EncyclopediaNavigation_OffersItsNormalAndDisabledArtwork()
        {
            SelectPage(ConfigureInterfaceWindow("Encyclopedia", new XElement("Encyclopedia")));
            ChooseInterfaceElement("Next button (shared)");
            TMP_Dropdown states = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceState");

            Assert.That(
                states.options.Select(option => option.text),
                Is.EqualTo(new[] { "Normal", "Disabled" })
            );
            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(row => row.Field.IsMedia)
                    .Select(row => row.Field.Caption),
                Is.EquivalentTo(new[] { "Normal image", "Disabled image" })
            );
        }

        [Test]
        public void Render_InterfaceScope_PreservesTheEncyclopediaArticleAndSharedArrowSelection()
        {
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                "Encyclopedia",
                new XElement(
                    "Encyclopedia",
                    new XElement(
                        "OverlayFrameImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            SelectPage(page);
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Next button (shared)"
            );
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            TMP_Dropdown scope = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope");

            scope.value = scope.options.FindIndex(option => option.text == "Empire");

            Assert.That(panels.captionText.text, Is.EqualTo("Article"));
            Assert.That(elements.captionText.text, Is.EqualTo("Next button (shared)"));
            Assert.That(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image => image.name == "DetailNextButtonImage"),
                Is.True
            );
        }

        [TestCase(434)]
        [TestCase(1200)]
        public void Render_InterfaceWorkspace_KeepsPreviewOutsideThePropertyScroll(int width)
        {
            ConfigureMessageTheme("Alliance");
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );
            Canvas.ForceUpdateCanvases();
            RectTransform preview = (RectTransform)view.transform.Find("InterfaceWorkspace/Canvas");
            ScrollAreaView properties = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            RectInt before = UILayout.GetSourceRect(preview);
            RectInt viewport = UILayout.GetSourceRect(properties.ScrollRoot);
            if (width < 760)
            {
                Assert.That(properties.ScrollRoot.gameObject.activeSelf, Is.False);
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "InterfacePane")
                    .onClick.Invoke();
                Assert.That(preview.gameObject.activeSelf, Is.False);
                Assert.That(properties.ScrollRoot.gameObject.activeSelf, Is.True);
            }
            else
                Assert.That(before.Overlaps(viewport), Is.False);
            Assert.That(properties.ViewportHeight, Is.GreaterThan(0));

            properties.AlignContentTop(-300);

            Assert.That(UILayout.GetSourceRect(preview), Is.EqualTo(before));
        }

        [Test]
        public void Render_InterfaceElement_ShowsArtworkEvenWhenTheWindowDoesNotUseIt()
        {
            ConfigureMessageTheme("Alliance");
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            int index = elements.options.FindIndex(option =>
                option.text == ContentPackEditorField.FormatName("ships arrived")
            );
            Assert.That(index, Is.GreaterThanOrEqualTo(0));

            elements.value = index;

            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "ImagePath");
            Assert.That(
                field.Field.XmlElement.Parent.Element("Key").Value,
                Is.EqualTo("ships_arrived")
            );
            Texture2D expected = assets.GetTexture(field.Field.Value);
            Assert.That(
                view.GetComponentsInChildren<RawImage>().Any(image => image.texture == expected),
                Is.True
            );
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            panels.value = panels.options.FindIndex(option => option.text == "Artwork only");
            RawImage artwork = view
                .transform.Find("InterfaceWorkspace/Canvas/ArtworkSlot/Artwork")
                .GetComponent<RawImage>();
            Assert.That(artwork.texture, Is.SameAs(expected));
        }

        [TestCase("Defense window", "Defense", "UnitListArea")]
        [TestCase(ContentEditorContentSections.ConstructionCategory, "Facility", "CountInputArea")]
        [TestCase("Encyclopedia", "Encyclopedia", "ArticleTextArea")]
        [TestCase("Advisor", "AdvisorReport", "ReportArea")]
        [TestCase("Fleet window", "Fleet", "FleetListArea")]
        [TestCase(ContentEditorContentSections.FacilitiesCategory, "Facility", "InventoryArea")]
        [TestCase("Combat", "BattleAlert", "HeaderArea")]
        [TestCase("Encyclopedia", "Encyclopedia", "SearchArea")]
        [TestCase(ContentEditorContentSections.FinderCategory, "Finder", "SearchArea")]
        [TestCase(ContentEditorContentSections.FinderCategory, "Finder", "ResultsArea")]
        [TestCase("Status window", "Status", "TextArea")]
        [TestCase("Missions", "Missions", "MissionListArea")]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "MissionOddsArea"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "MissionDropdownArea"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "TargetTitleArea"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "TargetNameArea"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "TargetImageArea"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "AgentsListArea"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "DecoysListArea"
        )]
        [TestCase("Messages", "Messages", "TextArea")]
        public void Render_InterfaceRegion_MovesResizesAndSavesOnlyTheSelectedFactionsLayout(
            string category,
            string windowName,
            string member
        )
        {
            ConfigureMessageTheme("Empire");
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                category,
                new XElement(
                    windowName,
                    new XElement(
                        windowName switch
                        {
                            "Status" or "AdvisorReport" => "BackgroundImagePath",
                            "MissionCreate" => "TitleImagePath",
                            "BattleAlert" => "FrameImagePath",
                            "Fleet" => "BannerImagePath",
                            "Facility" or "Defense" or "Missions" or "Messages" =>
                                "SelectionImagePath",
                            _ => "OverlayFrameImagePath",
                        },
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            ContentPackEditorRecord theme = page.RelatedRecords.Single(record =>
                record.Catalog.Faction == "Alliance"
            );
            ContentPackEditorRecord other = page.RelatedRecords.Single(record =>
                record.Catalog.Faction == "Empire"
            );
            string before = theme.Catalog.Document.Text;
            string otherBefore = other.Catalog.Document.Text;
            SelectPage(page);
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == ContentPackEditorField.FormatName(member)
            );
            ContentEditorArtworkEditTarget target =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(target => target.name == "InterfaceRegion-" + member);
            RectInt origin = UILayout.GetSourceRect((RectTransform)target.transform);
            Assert.That(theme.Catalog.Document.Text, Is.EqualTo(before));
            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.That(
                fields.Select(control => control.Field.MemberName),
                Is.EquivalentTo(new[] { "X", "Y", "Width", "Height", "Order" })
            );
            foreach (ContentEditorFieldView control in fields)
            {
                TMP_Text caption = control
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(text => text.name == "Label");
                Assert.That(
                    caption.GetPreferredValues(caption.text).x,
                    Is.LessThanOrEqualTo(caption.rectTransform.rect.width)
                );
            }
            Assert.That(
                fields
                    .Where(control => control.Field.MemberName != "Order")
                    .Select(control =>
                        ((RectTransform)control.GetComponentInChildren<TMP_InputField>().transform)
                            .offsetMin
                            .x
                    )
                    .Distinct()
                    .Count(),
                Is.EqualTo(1),
                "Position and size inputs must share one label column."
            );
            Assert.Throws<ArgumentException>(() =>
                project.SetField(
                    fields.Single(control => control.Field.MemberName == "Width").Field,
                    "0"
                )
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            using (project.BeginEdit("Edit window region"))
            {
                Assert.That(target.Nudge(new Vector2Int(2, 2)), Is.True);
                project.SetField(
                    fields.Single(control => control.Field.MemberName == "Width").Field,
                    (origin.width - 10).ToString(CultureInfo.InvariantCulture)
                );
                project.SetField(
                    fields.Single(control => control.Field.MemberName == "Height").Field,
                    (origin.height - 10).ToString(CultureInfo.InvariantCulture)
                );
            }
            RenderForm();
            target = view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(target => target.name == "InterfaceRegion-" + member);
            Assert.That(
                UILayout.GetSourceRect((RectTransform)target.transform),
                Is.EqualTo(
                    new RectInt(origin.x + 2, origin.y + 2, origin.width - 10, origin.height - 10)
                )
            );
            Assert.That(other.Catalog.Document.Text, Is.EqualTo(otherBefore));
            Assert.That(project.Undo(), Is.True);
            Assert.That(theme.Catalog.Document.Text, Is.EqualTo(before));
            Assert.That(project.Redo(), Is.True);
            ContentPackEditorStorage.Save(project);
            using ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                TestContent.Pack.ContentRootPath,
                project.PackRootPath
            );
            ContentPackEditorRecord saved = reopened
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == nameof(FactionTheme) && record.Catalog.Faction == "Alliance"
                );
            XElement area = saved
                .Element.Element("StrategyWindows")
                .Element(windowName)
                .Element(member == "CountInputArea" ? "ConstructionLayout" : "Layout")
                .Element(member);
            Assert.That((int)area.Element("Width"), Is.EqualTo(origin.width - 10));
            Assert.That((int)area.Element("X"), Is.EqualTo(origin.x + 2));
        }

        [TestCase("Status window", "Status", true)]
        [TestCase("Missions", "Missions", false)]
        [TestCase(ContentEditorContentSections.MissionCreateCategory, "MissionCreate", false)]
        [TestCase("Messages", "Messages", false)]
        public void Render_InterfaceScope_OffersNeutralOnlyWhereTheWindowUsesIt(
            string category,
            string windowName,
            bool neutral
        )
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    category,
                    new XElement(
                        windowName,
                        new XElement(
                            windowName switch
                            {
                                "Status" => "BackgroundImagePath",
                                "MissionCreate" => "TitleImagePath",
                                _ => "SelectionImagePath",
                            },
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );

            TMP_Dropdown scope = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope");

            Assert.That(scope.options.Any(option => option.text == "Neutral"), Is.EqualTo(neutral));
        }

        [Test]
        public void Render_MissionsPreview_UsesAnActualPlanetForTheMissionTarget()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Missions",
                    new XElement(
                        "Missions",
                        new XElement(
                            "AgentsTab",
                            new XElement(
                                "ActiveImagePath",
                                "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                            )
                        )
                    )
                )
            );
            ContentPackEditorRecord planet = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.Planets)
                .First();

            TMP_Text target = view.GetComponentInChildren<MissionsWindowView>()
                .GetComponentsInChildren<TMP_Text>()
                .Single(text => text.name == "TargetNameTextField");

            Assert.That(target.text, Is.EqualTo(planet.Name));
            RawImage image = view.GetComponentInChildren<MissionsWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "TargetImage");
            Assert.That(
                image.texture,
                Is.SameAs(assets.GetTexture(planet.Element.Element("PlanetIconPath").Value))
            );
            Assert.That(
                UILayout.GetSourceRect(image.rectTransform).size,
                Is.EqualTo(new Vector2Int(37, 37))
            );
        }

        [Test]
        public void Render_CreateMissionInterface_ShowsTheMissionCreationWindow()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.MissionCreateCategory,
                    new XElement(
                        "MissionCreate",
                        new XElement(
                            "TitleImagePath",
                            "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missioncreate-title"
                        )
                    )
                )
            );

            Assert.That(view.GetComponentInChildren<MissionCreateWindowView>(), Is.Not.Null);
            Assert.That(view.GetComponentInChildren<MissionsWindowView>(), Is.Null);
        }

        [Test]
        public void Render_ClickTargetPortraitThenDragItsCorner_ResizesTheMissionTarget()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.MissionCreateCategory,
                    new XElement(
                        "MissionCreate",
                        new XElement(
                            "TitleImagePath",
                            "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missioncreate-title"
                        )
                    )
                )
            );
            Canvas.ForceUpdateCanvases();
            var preview = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            var target = (RectTransform)
                preview
                    .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(control => control.name == "InterfaceRegion-TargetImageArea")
                    .transform;
            Vector2 Screen(Vector2 local) =>
                RectTransformUtility.WorldToScreenPoint(null, target.TransformPoint(local));
            preview.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 1,
                    position = Screen(target.rect.center),
                }
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            Assert.That(elements.options[elements.value].text, Is.EqualTo("Target image area"));
            RectInt original = UILayout.GetSourceRect(target);
            Vector2 corner = new(target.rect.xMax - 1, target.rect.yMin + 1);
            Vector2 start = Screen(corner);
            var drag = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pressPosition = start,
                position = start,
            };
            IReadOnlyList<ContentEditorArtworkPlacementChange> changes = null;
            view.ArtworkPlacementSubmitted += submitted => changes = submitted;
            preview.OnBeginDrag(drag);
            drag.position = Screen(corner + new Vector2(8, -4));
            preview.OnDrag(drag);
            preview.OnEndDrag(drag);
            Assert.That(changes, Is.Not.Null);
            Assert.That(
                changes.Select(change => (change.Field.MemberName, change.Value)),
                Is.EquivalentTo(
                    new[] { ("Width", original.width + 8), ("Height", original.height + 4) }
                )
            );
        }

        [TestCase("Missions", "Missions", "SelectionImagePath", "MissionsWindow")]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "TitleImagePath",
            "MissionCreateWindow"
        )]
        [TestCase("Fleet window", "Fleet", "BannerImagePath", "FleetWindow")]
        [TestCase("Defense window", "Defense", "SelectionImagePath", "DefenseWindow")]
        [TestCase(
            ContentEditorContentSections.FacilitiesCategory,
            "Facility",
            "SelectionImagePath",
            "FacilityWindow"
        )]
        [TestCase(
            ContentEditorContentSections.ConstructionCategory,
            "Facility",
            "SelectionImagePath",
            "ConstructionWindow"
        )]
        [TestCase("Messages", "Messages", "SelectionImagePath", "MessagesWindow")]
        [TestCase("Status window", "Status", "BackgroundImagePath", "StatusWindow")]
        [TestCase("Advisor", "AdvisorReport", "BackgroundImagePath", "AdvisorReportWindow")]
        [TestCase("Combat", "BattleAlert", "FrameImagePath", "BattleAlertWindow")]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "ResultFrameImagePath",
            "BattleAlertWindow"
        )]
        [TestCase("Encyclopedia", "Encyclopedia", "OverlayFrameImagePath", "EncyclopediaWindow")]
        [TestCase(
            ContentEditorContentSections.FinderCategory,
            "Finder",
            "SystemFinderBackgroundImagePath",
            "FinderWindow"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "TitleImagePath",
            "MissionCreateWindow",
            "Agents and decoys"
        )]
        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "TitleImagePath",
            "MissionCreateWindow",
            "Mission choices"
        )]
        [TestCase(
            "Messages",
            "Messages",
            "SelectionImagePath",
            "MessagesWindow",
            "Mission response"
        )]
        [TestCase("Messages", "Messages", "SelectionImagePath", "MessagesWindow", "Message list")]
        [TestCase(
            "Encyclopedia",
            "Encyclopedia",
            "OverlayFrameImagePath",
            "EncyclopediaDetailWindow",
            "Article"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "ResultFrameImagePath",
            "BattleAlertWindow",
            "Fleet losses"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "ResultFrameImagePath",
            "BattleAlertWindow",
            "Fleet personnel"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "ResultFrameImagePath",
            "BattleAlertWindow",
            "Planetary losses"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "ResultFrameImagePath",
            "BattleAlertWindow",
            "Planetary personnel"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "ResultFrameImagePath",
            "BattleAlertWindow",
            "Direct forces"
        )]
        [TestCase(
            "Advisor",
            "AdvisorReport",
            "BackgroundImagePath",
            "AdvisorReportWindow",
            "Objectives"
        )]
        public void Render_InterfaceWindow_AllVisibleControlsHaveMovableResizableTargets(
            string category,
            string themeName,
            string artworkName,
            string windowName,
            string panel = null
        )
        {
            var page = ConfigureInterfaceWindow(
                category,
                new XElement(
                    themeName,
                    new XElement(
                        artworkName,
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            SelectPage(page);
            if (panel != null)
            {
                var picker = view.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(item => item.name == "InterfacePanel");
                int index = picker.options.FindIndex(option => option.text == panel);
                Assert.That(index, Is.GreaterThanOrEqualTo(0), panel);
                picker.value = index;
            }
            var preview = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            Assert.That(preview, Is.Not.Null, category);
            var window = preview.transform.Find(windowName);
            AssertEditableInterfaceControls(window, category);
        }

        [TestCase(ContentEditorContentSections.PlanetWindowHeaderPageKey, "PlanetWindowShell")]
        [TestCase(ContentEditorContentSections.PlanetSectorWindowPageKey, "Sector")]
        [TestCase(ContentEditorContentSections.ConfirmationWindowPageKey, "ConfirmationDialog")]
        [TestCase("interfaces/surfaces/strategy-view", "StrategyView")]
        [TestCase("interfaces/surfaces/galactic-information-display", "GalacticInformationDisplay")]
        [TestCase(ContentEditorContentSections.ConfirmationWindowPageKey, "ConfirmDialogWindow")]
        [TestCase("interfaces/surfaces/finder/fleet-finder", "FinderWindow")]
        [TestCase("interfaces/surfaces/finder/ship-finder", "FinderWindow")]
        [TestCase("interfaces/surfaces/finder/troop-finder", "FinderWindow")]
        [TestCase("interfaces/surfaces/finder/officer-finder", "FinderWindow")]
        [TestCase("interfaces/surfaces/finder/special-forces-finder", "FinderWindow")]
        public void Render_InterfaceSurface_AllVisibleControlsHaveMovableResizableTargets(
            string key,
            string surface
        )
        {
            if (surface == "GalacticInformationDisplay")
            {
                ConfigureGalacticInformationDisplay();
                key = ContentEditorContentSections.GetInterfacePageKey(
                    ContentEditorContentSections.GalacticInformationDisplayCategory
                );
            }
            var navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(key));
            if (surface == "ConfirmDialogWindow")
            {
                var picker = view.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(item => item.name == "InterfacePanel");
                picker.value = picker.options.FindIndex(option =>
                    option.text == "Strategy command"
                );
            }
            Transform window =
                surface == "Sector"
                    ? view.GetComponentInChildren<PlanetSectorWindowView>().transform
                    : view.GetComponentInChildren<ContentEditorArtworkWindowPreview>()
                        .transform.Find(surface);
            Assert.That(window, Is.Not.Null, surface);
            AssertEditableInterfaceControls(window, surface);
        }

        [Test]
        public void Render_MainMenu_BackdropLayersCanBeSelectedThroughTheWindshield()
        {
            var navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            Canvas.ForceUpdateCanvases();
            var preview = view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            var viewport = (RectTransform)preview.transform.Find("Viewport");
            var layers = preview
                .EditableControls.Where(control =>
                    control.ID is "Cockpit" or "Planet" or "Starfield"
                )
                .Select(control =>
                    control.Target.GetComponentInChildren<ContentEditorArtworkEditTarget>()
                )
                .ToArray();
            var picked = new HashSet<string>();
            for (int y = 1; y < 8; y++)
            for (int x = 1; x < 12; x++)
            {
                Vector2 local = Rect.NormalizedToPoint(viewport.rect, new Vector2(x / 12f, y / 8f));
                Vector2 point = RectTransformUtility.WorldToScreenPoint(
                    null,
                    viewport.TransformPoint(local)
                );
                preview.OnPointerClick(
                    new PointerEventData(null)
                    {
                        button = PointerEventData.InputButton.Left,
                        pressPosition = point,
                        position = point,
                    }
                );
                var selected = layers.FirstOrDefault(layer => layer.IsSelectedForPlacement);
                if (selected != null)
                    picked.Add(selected.transform.parent.name);
            }
            Assert.That(picked, Is.EquivalentTo(new[] { "Cockpit", "Planet", "Starfield" }));
        }

        [Test]
        public void Render_MainMenu_AllLaunchControlsAndArtworkHaveMovableResizableTargets()
        {
            var navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
            var preview = view.GetComponentInChildren<ContentEditorMainMenuPreview>();
            var controls = preview
                .LaunchControls.Concat(preview.EditableControls.Select(control => control.Target))
                .Concat(
                    preview
                        .EditableControls.Where(control => control.Selection != null)
                        .Select(control => control.Selection.rectTransform)
                )
                .ToArray();
            Assert.That(controls, Is.Not.Empty);
            var missing = controls
                .Where(control =>
                    control
                        .Find("Artwork edit target")
                        ?.GetComponent<ContentEditorArtworkEditTarget>()
                        is not { CanMove: true, CanResize: true }
                )
                .Select(control => control.name);
            Assert.That(missing, Is.Empty);
        }

        /// <summary>
        /// Verifies each rendered graphic or input control has an editor target on its own rectangle or its dedicated layout region.
        /// </summary>
        /// <param name="window">The live gameplay hierarchy in the editor preview.</param>
        /// <param name="category">The surface being inspected.</param>
        private static void AssertEditableInterfaceControls(Transform window, string category)
        {
            var separateHandles = window
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Where(handle => handle.CanMove && handle.CanResize)
                .Select(handle => handle.name)
                .ToHashSet();
            var owner = window
                .GetComponents<MonoBehaviour>()
                .FirstOrDefault(component =>
                    component.GetType().GetProperty("LayoutRegions") != null
                );
            var regions =
                owner?.GetType().GetProperty("LayoutRegions").GetValue(owner)
                as IReadOnlyDictionary<string, WindowLayoutRegion>;
            var controlsWithHandles = (regions ?? new Dictionary<string, WindowLayoutRegion>())
                .Where(pair => separateHandles.Contains("InterfaceRegion-" + pair.Key))
                .Select(pair => pair.Value.Control)
                .ToHashSet();
            if (
                window.TryGetComponent(out ConfirmationDialogView confirmation)
                && separateHandles.Contains(
                    "InterfaceRegion-" + nameof(ContentPackDefinition.ConfirmationMessageArea)
                )
            )
                controlsWithHandles.Add(confirmation.MessageAreaTransform);
            var scrollAreas = window
                .GetComponentsInChildren<ScrollAreaView>()
                .Select(area => area.transform)
                .ToArray();
            foreach (Transform area in scrollAreas)
            {
                Assert.That(
                    controlsWithHandles.Any(ownerRect => area.IsChildOf(ownerRect))
                        || area.GetComponent<ContentEditorArtworkEditTarget>()
                            is { CanMove: true, CanResize: true },
                    Is.True,
                    category + "/" + area.name
                );
                var childTargets = area.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Where(target =>
                        target.transform != area && (target.CanMove || target.Field != null)
                    )
                    .Select(target => target.name);
                Assert.That(childTargets, Is.Empty, category + "/" + area.name);
            }
            var visible = window
                .GetComponentsInChildren<RectTransform>()
                .Where(control =>
                    control.TryGetComponent(out Graphic graphic)
                        && graphic.enabled
                        && graphic is not TMP_SubMeshUI
                    || control.TryGetComponent<Selectable>(out _)
                    || control.TryGetComponent<ScrollRect>(out _)
                )
                .Where(control =>
                {
                    for (Transform parent = control; parent != window; parent = parent.parent)
                        if (parent.name is "ContentEditorArtworkHoverFrame" or "ResizeGrips")
                            return false;
                    return control != window
                        && !scrollAreas.Any(area => control.IsChildOf(area))
                        && control.GetComponentInParent<FacilityInventoryItemView>() == null;
                })
                .ToArray();
            Assert.That(visible, Is.Not.Empty, category);
            var missing = visible
                .Where(control =>
                    !controlsWithHandles.Contains(control)
                    && control.GetComponent<ContentEditorArtworkEditTarget>()
                        is not { CanMove: true, CanResize: true }
                )
                .Select(control =>
                    control.GetComponent<InterfaceLayerBinding>()?.ID
                    ?? control.parent.name + "/" + control.name
                )
                .Distinct()
                .ToArray();
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        [Test]
        public void Render_InterfaceDrag_AfterTheWindowMovesTheControl_UsesItsVisiblePosition()
        {
            var page = ConfigureInterfaceWindow(
                ContentEditorContentSections.CombatResultsCategory,
                new XElement(
                    "BattleAlert",
                    new XElement(
                        "ResultFrameImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            SelectPage(page);
            var panel = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfacePanel");
            panel.value = panel.options.FindIndex(option => option.text == "Fleet losses");
            var target = view.GetComponentInChildren<BattleAlertWindowView>()
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(control => control.name == "ResultFleetDestroyedHeaderTextField");
            var rect = (RectTransform)target.transform;
            UILayout.SetSourceRect(rect, 47, 12, 60, 18);
            Assert.That(target.BeginMove(), Is.True);
            var changes = target.CompleteMove(new Vector2Int(3, 0));
            Assert.That(
                changes.Select(change => change.Field.MemberName),
                Is.EqualTo(new[] { "X" })
            );
            Assert.That(changes.Single().Value, Is.EqualTo(50));
        }

        [TestCase(
            ContentEditorContentSections.MissionCreateCategory,
            "MissionCreate",
            "MissionCreateWindow/MissionSelection/SelectedMissionImage/MissionOddsOverlay/FoilOddsTextField",
            "Foil odds text"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "BattleAlertWindow/ResultFleetDestroyedHeaderTextField",
            "Result fleet destroyed header text"
        )]
        [TestCase(
            ContentEditorContentSections.CombatResultsCategory,
            "BattleAlert",
            "BattleAlertWindow/ResultRowsScrollArea",
            "Result rows scroll area"
        )]
        public void Render_InterfaceChildPlacement_SavesAndLoadsTheSelectedPrefabControl(
            string category,
            string themeName,
            string id,
            string caption
        )
        {
            var page = ConfigureInterfaceWindow(
                category,
                new XElement(
                    themeName,
                    new XElement(
                        themeName == "MissionCreate" ? "TitleImagePath"
                            : themeName == "Fleet" ? "BannerImagePath"
                            : themeName == "Finder" ? "SystemFinderBackgroundImagePath"
                            : "ResultFrameImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            var theme = page.RelatedRecords.Single(record => record.Catalog.Faction == "Alliance");
            string before = theme.Catalog.Document.Text;
            SelectPage(page);
            if (category == ContentEditorContentSections.CombatResultsCategory)
            {
                var panel = view.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(item => item.name == "InterfacePanel");
                int losses = panel.options.FindIndex(option => option.text == "Fleet losses");
                Assert.That(losses, Is.GreaterThanOrEqualTo(0));
                panel.value = losses;
                var graphic = view.GetComponentInChildren<BattleAlertWindowView>()
                    .GetComponentsInChildren<InterfaceLayerBinding>()
                    .Single(binding => binding.ID == id);
                Assert.That(
                    graphic.GetComponent<ContentEditorArtworkEditTarget>().CanResize,
                    Is.True
                );
            }
            var picker = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfaceElement");
            int index = picker.options.FindIndex(option =>
                option.text.EndsWith(caption, StringComparison.Ordinal)
            );
            Assert.That(index, Is.GreaterThanOrEqualTo(0), id);
            picker.value = index;
            Assert.That(theme.Catalog.Document.Text, Is.EqualTo(before));
            var fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(control => control.Field)
                .Where(field =>
                    field?.ContainerType == typeof(InterfaceLayer)
                    && field.MemberName != nameof(InterfaceLayer.Order)
                )
                .ToArray();
            Assert.That(
                fields.Select(field => field.MemberName),
                Is.EquivalentTo(new[] { "X", "Y", "Width", "Height" })
            );
            project.SetField(fields.Single(field => field.MemberName == "X"), "12");
            project.SetField(fields.Single(field => field.MemberName == "Width"), "37");
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                TestContent.Pack.ContentRootPath,
                project.PackRootPath
            );
            var saved = reopened
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Key == theme.Key);
            var layer = ContentEditorPresentation
                .GetFactionTheme(saved)
                .InterfaceLayers.Single(entry => entry.ID == id);
            Assert.That(layer.X, Is.EqualTo(12));
            Assert.That(layer.Y, Is.Null);
            Assert.That(layer.Height, Is.Null);
            Assert.That(layer.Width, Is.EqualTo(37));
            Assert.That(layer.Order, Is.Null);
        }

        [Test]
        public void Render_AdvisorObjectivesPanel_SelectsTheReportAreaForObjectiveRows()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Advisor",
                    new XElement(
                        "AdvisorReport",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        ),
                        new XElement(
                            "Objectives",
                            new XElement(
                                "AdvisorObjectiveTheme",
                                new XElement("TrueText", "Hold the capital"),
                                new XElement("FalseText", "Recover the capital")
                            )
                        )
                    )
                )
            );
            var panel = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfacePanel");
            int objectives = panel.options.FindIndex(option => option.text == "Objectives");
            Assert.That(objectives, Is.GreaterThanOrEqualTo(0));
            panel.value = objectives;
            var label = view.GetComponentInChildren<AdvisorReportWindowView>()
                .GetComponentsInChildren<TMP_Text>()
                .Single(item => item.text == "Hold the capital");
            Assert.That(label.GetComponent<ContentEditorArtworkEditTarget>(), Is.Null);
            var handle = view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(target => target.name == "InterfaceRegion-ReportArea");
            Assert.That(handle.CanMove && handle.CanResize, Is.True);
            Assert.That(
                GetInterfaceElementPicker()
                    .options.Any(option =>
                        option.text.Contains("Objective row /")
                        || option.text.Contains("Overview row /")
                    ),
                Is.False
            );
        }

        [Test]
        public void Render_PendingCombat_OnlyShowsResultHeadingsAfterBattle()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Combat",
                    new XElement(
                        "BattleAlert",
                        new XElement(
                            "FrameImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            Assert.That(
                GetInterfaceElementPicker()
                    .options.Any(option =>
                        option.text.EndsWith(
                            "Result fleet destroyed header text",
                            StringComparison.Ordinal
                        )
                    ),
                Is.False
            );

            var state = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfaceState");
            int disabled = state.options.FindIndex(option => option.text == "Disabled");
            Assert.That(disabled, Is.GreaterThanOrEqualTo(0));
            state.value = disabled;
            var reason = view.GetComponentInChildren<BattleAlertWindowView>()
                .GetComponentsInChildren<TMP_Text>()
                .Single(item => item.text == "3D combat is unavailable for these forces.");
            Assert.That(reason.GetComponent<ContentEditorArtworkEditTarget>().CanResize, Is.True);
        }

        [TestCase(0.27f)]
        [TestCase(0.75f)]
        public void Render_DragOpenMissionList_MovesTheListAtThePointer(float height)
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.MissionCreateCategory,
                    new XElement(
                        "MissionCreate",
                        new XElement(
                            "TitleImagePath",
                            "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missioncreate-title"
                        )
                    )
                )
            );
            var panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(p => p.name == "InterfacePanel");
            panels.value = panels.options.FindIndex(option => option.text == "Mission choices");
            Canvas.ForceUpdateCanvases();
            var preview = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            var popup = preview
                .GetComponentInChildren<MissionCreateWindowView>()
                .LayoutRegions[nameof(MissionCreateWindowLayout.MissionDropdownArea)]
                .Control;
            Vector2 local = Rect.NormalizedToPoint(popup.rect, new Vector2(0.5f, height));
            Vector2 Screen(Vector2 point) =>
                RectTransformUtility.WorldToScreenPoint(null, popup.TransformPoint(point));
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = Screen(local),
                pressPosition = Screen(local),
            };
            IReadOnlyList<ContentEditorArtworkPlacementChange> edits = null;
            view.ArtworkPlacementSubmitted += changes => edits = changes;
            preview.OnBeginDrag(pointer);
            pointer.position = Screen(local + new Vector2(8, -5));
            preview.OnDrag(pointer);
            preview.OnEndDrag(pointer);
            Assert.That(edits, Is.Not.Null.And.Not.Empty);
            Assert.That(
                edits.Select(change => change.Field.Container.Name.LocalName).Distinct(),
                Is.EquivalentTo(new[] { nameof(MissionCreateWindowLayout.MissionDropdownArea) })
            );
        }

        [TestCase(680)]
        [TestCase(1100)]
        public void Render_SelectMissionLayer_UsesTheSelectedControlForPlacement(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.MissionCreateCategory,
                    new XElement(
                        "MissionCreate",
                        new XElement(
                            "TitleImagePath",
                            "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missioncreate-title"
                        )
                    )
                )
            );
            if (width == 680)
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "InterfacePane")
                    .onClick.Invoke();

            var picker = GetInterfaceElementPicker();
            foreach (
                var (caption, id) in new[]
                {
                    ("Personnel background image", "MissionCreateWindow/PersonnelBackgroundImage"),
                    (
                        "Dropdown frame top image",
                        "MissionCreateWindow/MissionSelection/Dropdown/DropdownFrameTopImage"
                    ),
                }
            )
            {
                int index = picker.options.FindIndex(option =>
                    option.text.EndsWith(caption, StringComparison.Ordinal)
                );
                Assert.That(index, Is.GreaterThanOrEqualTo(0), caption);
                picker.value = index;
                var fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(control => control.Field)
                    .Where(field => field?.ContainerType == typeof(InterfaceLayer))
                    .ToArray();
                var x = fields.Single(field => field.MemberName == nameof(InterfaceLayer.X));
                Assert.That((string)x.Container.Attribute("ID"), Is.EqualTo(id));
                var height = fields.Single(field =>
                    field.MemberName == nameof(InterfaceLayer.Height)
                );
                Assert.Throws<ArgumentException>(() => project.SetField(height, "0"));
                project.SetField(x, "27");
                XElement saved = x
                    .Record.Element.Element(nameof(FactionTheme.InterfaceLayers))
                    .Elements(nameof(InterfaceLayer))
                    .Single(layer => (string)layer.Attribute("ID") == id);
                Assert.That((int)saved.Element(nameof(InterfaceLayer.X)), Is.EqualTo(27));
                Assert.That(saved.Element(nameof(InterfaceLayer.Height)), Is.Null);
            }
        }

        [TestCase("Target image area", "Window preview")]
        [TestCase("Foil odds text", "Window preview")]
        [TestCase("Dropdown frame top image", "Mission choices")]
        public void Render_SelectingAMissionFieldFromPersonnel_ShowsItsPane(
            string caption,
            string expectedPanel
        )
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.MissionCreateCategory,
                    new XElement(
                        "MissionCreate",
                        new XElement(
                            "TitleImagePath",
                            "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missioncreate-title"
                        )
                    )
                )
            );
            var panel = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfacePanel");
            panel.value = panel.options.FindIndex(option => option.text == "Agents and decoys");
            var window = view.GetComponentInChildren<MissionCreateWindowView>();
            var target = window.LayoutRegions[nameof(MissionCreateWindowLayout.TargetImageArea)];
            Assert.That(window.IsRegionVisible(target.Control), Is.False);

            var elements = GetInterfaceElementPicker();
            int index = elements.options.FindIndex(option =>
                option.text.EndsWith(caption, StringComparison.Ordinal)
            );
            Assert.That(index, Is.GreaterThanOrEqualTo(0), caption);
            elements.value = index;

            Assert.That(panel.options[panel.value].text, Is.EqualTo(expectedPanel));
            Assert.That(window.IsRegionVisible(target.Control), Is.True);
            var dropdown = window.LayoutRegions[
                nameof(MissionCreateWindowLayout.MissionDropdownArea)
            ];
            Assert.That(
                window.IsRegionVisible(dropdown.Control),
                Is.EqualTo(expectedPanel == "Mission choices")
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Render_MissionParticipants_DraggingEditsTheWholeAgentsList(bool resize)
        {
            var page = ConfigureInterfaceWindow(
                ContentEditorContentSections.MissionCreateCategory,
                new XElement(
                    "MissionCreate",
                    new XElement(
                        "TitleImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            SelectPage(page);
            var panel = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfacePanel");
            panel.value = panel.options.FindIndex(option => option.text == "Agents and decoys");
            var preview = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            var window = preview.GetComponentInChildren<MissionCreateWindowView>();
            var area = window
                .LayoutRegions[nameof(MissionCreateWindowLayout.AgentsListArea)]
                .Control.GetComponent<ScrollAreaView>();
            Assert.That(area.GetComponentsInChildren<MissionParticipantRowView>(), Is.Not.Empty);
            Assert.That(
                GetInterfaceElementPicker()
                    .options.Any(option =>
                        option.text.Contains("Participant row", StringComparison.OrdinalIgnoreCase)
                        || option.text.Contains(
                            "Dropdown item row",
                            StringComparison.OrdinalIgnoreCase
                        )
                    ),
                Is.False
            );
            var target = preview
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(handle => handle.name == "InterfaceRegion-AgentsListArea");
            var rect = (RectTransform)target.transform;
            Canvas.ForceUpdateCanvases();
            RectInt original = UILayout.GetSourceRect(
                (RectTransform)area.transform,
                window.transform
            );
            float viewportWidth = area.ViewportWidth;
            Vector2 corner = new(rect.rect.xMax - 1, rect.rect.yMin + 1);
            Vector2 Screen(Vector2 point) =>
                RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(point));
            var drag = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pressPosition = Screen(resize ? corner : rect.rect.center),
            };
            int width = Mathf.RoundToInt(rect.rect.width);
            Assert.That(target.BeginMove(drag), Is.True);
            var changes = target.CompleteMove(new Vector2Int(7, 5));
            using (project.BeginEdit("Edit agents list"))
                foreach (var change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            var theme = page.RelatedRecords.Single(record => record.Catalog.Faction == "Alliance");
            var layout = ContentEditorPresentation
                .GetFactionTheme(theme)
                .StrategyWindows.MissionCreate.Layout;
            var saved = layout.AgentsListArea;
            if (resize)
                Assert.That(saved.Width, Is.EqualTo(width + 7));
            else
                Assert.That(
                    new Vector2Int(saved.X, saved.Y),
                    Is.EqualTo(original.position + new Vector2Int(7, 5))
                );
            window.ApplyLayout(layout);
            Assert.That(area.ViewportWidth, Is.EqualTo(viewportWidth + (resize ? 7 : 0)));
            Assert.That(project.Undo(), Is.True);
        }

        [TestCase("Close button area", "CloseButtonImage")]
        [TestCase("Mission tab area", "MissionTabButtonImage")]
        [TestCase("Personnel tab area", "PersonnelTabButtonImage")]
        [TestCase("Info button area", "InfoButtonImage")]
        [TestCase("Confirm button area", "OkButtonImage")]
        [TestCase("Cancel button area", "CancelButtonImage")]
        [TestCase("Mission dropdown button area", "DropdownButtonImage")]
        [TestCase("Mission odds checkbox area", "MissionOddsCheckbox")]
        [TestCase("Move to decoys button area", "MoveRightButtonImage")]
        [TestCase("Move to agents button area", "MoveLeftButtonImage")]
        public void Render_MissionCreateButton_DragsItsVisibleControlAndSupportsUndo(
            string element,
            string buttonName
        )
        {
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                ContentEditorContentSections.MissionCreateCategory,
                new XElement(
                    nameof(StrategyWindowsTheme.MissionCreate),
                    new XElement(
                        nameof(MissionCreateWindowTheme.TitleImagePath),
                        "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missioncreate-title"
                    )
                )
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                using (project.BeginEdit("Move mission control"))
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
            };
            SelectPage(page);
            ChooseInterfaceElement(element);
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkEditTarget control =
                view.GetComponentInChildren<MissionCreateWindowView>()
                    .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(target => target.name == buttonName);
            RectTransform rect = (RectTransform)control.transform;
            RectInt original = UILayout.GetSourceRect(rect);
            RectTransform parent = (RectTransform)rect.parent;
            Vector3 center = parent.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
            Vector2 start = RectTransformUtility.WorldToScreenPoint(
                null,
                parent.TransformPoint(center)
            );
            Vector2 end = RectTransformUtility.WorldToScreenPoint(
                null,
                parent.TransformPoint(center + new Vector3(6, 4, 0))
            );
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = control.gameObject,
                pressPosition = start,
                position = start,
            };

            control.OnBeginDrag(drag);
            drag.position = end;
            control.OnDrag(drag);

            RectInt moved = new(original.x + 6, original.y - 4, original.width, original.height);
            Assert.That(UILayout.GetSourceRect(rect), Is.EqualTo(moved));
            control.OnEndDrag(drag);
            RenderForm();
            Assert.That(UILayout.GetSourceRect(rect), Is.EqualTo(moved));
            Assert.That(project.Undo(), Is.True);
            RenderForm();
            Assert.That(UILayout.GetSourceRect(rect), Is.EqualTo(original));
        }

        [Test]
        public void Render_MissionCreatePersonnelArtwork_ShowsThePersonnelHeader()
        {
            const string artwork = "Pack/Factions/Alliance/Strategy/UI/Windows/Missions/";
            const string header = artwork + "missioncreate-agents-header";
            ((RectTransform)view.transform).sizeDelta = new Vector2(1200, 900);
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.MissionCreateCategory,
                    new XElement(
                        "MissionCreate",
                        new XElement("TitleImagePath", artwork + "missioncreate-title"),
                        new XElement("AgentsHeaderImagePath", header)
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            int agentsHeader = elements.options.FindIndex(option =>
                option.text == "Agents header image"
            );
            Assert.That(agentsHeader, Is.GreaterThanOrEqualTo(0));

            elements.value = agentsHeader;

            RawImage image = view.GetComponentInChildren<MissionCreateWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Single(control => control.name == "AgentsHeaderImage");
            Assert.That(image.texture, Is.SameAs(assets.GetTexture(header)));

            var panel = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "InterfacePanel");
            Assert.That(panel.options[panel.value].text, Is.EqualTo("Agents and decoys"));
            panel.value = panel.options.FindIndex(option => option.text == "Mission choices");
            var window = view.GetComponentInChildren<MissionCreateWindowView>();
            var dropdown = window.LayoutRegions[
                nameof(MissionCreateWindowLayout.MissionDropdownArea)
            ];
            Assert.That(window.IsRegionVisible(dropdown.Control), Is.True);
        }

        [TestCase("missions/Diplomacy", "Mission setup icon", "LargeImagePath")]
        [TestCase("missions/ResearchFacilityDesign", "Mission setup icon", "LargeImagePath")]
        [TestCase(ContentEditorContentSections.MapMarkersPageKey, "Small", "Small")]
        public void Render_ArtworkNavigation_ShowsEditableFieldsInGeneral(
            string key,
            string label,
            string member
        )
        {
            ContentPackEditorRecord neutral = ContentEditorPresentation.GetNeutralThemeRecord(
                project.GetCatalogs()
            );
            XDocument xml = XDocument.Parse(neutral.Catalog.Document.Text);
            XElement theme = xml.Descendants(nameof(FactionTheme)).Single();
            theme.SetElementValue("MissionIcons", null);
            theme.SetElementValue("GalaxyBackground", null);
            theme.Add(
                XElement.Parse(
                    "<MissionIcons><Icons><MissionIconTheme><Key>ResearchFacilityDesign</Key>"
                        + "<LargeImagePath>Pack/Factions/Alliance/Strategy/Messages/Images/advice</LargeImagePath>"
                        + "</MissionIconTheme></Icons></MissionIcons>"
                )
            );
            theme.Add(
                XElement.Parse(
                    "<GalaxyBackground><PlanetIcons><Small>Pack/Factions/Alliance/Strategy/Messages/Images/advice</Small>"
                        + "</PlanetIcons></GalaxyBackground>"
                )
            );
            project.SetDocumentText(neutral.Catalog.Document, xml.ToString());
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(key);
            string before = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.Address == neutral.Catalog.Document.Address)
                .Document.Text;

            SelectPage(page);

            Assert.That(
                view.transform.parent.GetComponentsInChildren<TMP_Text>()
                    .Any(text => text.text == label),
                Is.True
            );
            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.That(
                fields.Any(field =>
                    field.Field.MediaType == ContentPackEditorMediaType.Image
                    && field.Field.MemberName == member
                ),
                Is.True
            );
            Assert.That(
                project
                    .GetCatalogs()
                    .Single(catalog => catalog.Document.Address == neutral.Catalog.Document.Address)
                    .Document.Text,
                Is.EqualTo(before)
            );
        }

        [Test]
        public void Render_MissionsTab_OffersItsLayoutAndArtworkInOneInspector()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Missions",
                    new XElement(
                        "Missions",
                        new XElement(
                            "AgentsTab",
                            new XElement(
                                "ActiveImagePath",
                                "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                            )
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");

            elements.value = elements.options.FindIndex(option => option.text == "Agents tab");

            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(control => control.Field.MemberName),
                Is.EquivalentTo(new[] { "ActiveImagePath", "X", "Y", "Width", "Height", "Order" })
            );
            Assert.That(elements.options.Any(option => option.text == "Agents tab area"), Is.False);
        }

        [TestCase("Status window", "Status", "CloseButtonArea")]
        [TestCase("Messages", "Messages", "NextButtonArea")]
        public void Render_InterfaceImage_OffersEdgeResizeWithoutACornerBlock(
            string category,
            string window,
            string member
        )
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    category,
                    new XElement(
                        window,
                        new XElement(
                            window == "Status" ? "BackgroundImagePath" : "SelectionImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == ContentPackEditorField.FormatName(member)
            );
            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(control => !control.Field.IsMedia)
                    .Select(control => control.Field.MemberName),
                Is.EquivalentTo(new[] { "X", "Y", "Width", "Height", "Order" })
            );
            ContentEditorArtworkEditTarget target =
                window == "Status"
                    ? view.GetComponentInChildren<StatusWindowView>()
                        .LayoutRegions[member]
                        .Control.GetComponent<ContentEditorArtworkEditTarget>()
                    : view.GetComponentsInChildren<RawImage>()
                        .Single(control => control.name == "DetailNextButtonImage")
                        .GetComponent<ContentEditorArtworkEditTarget>();
            RectTransform rect = (RectTransform)target.transform;
            RectTransform outline = (RectTransform)rect.Find("ContentEditorArtworkHoverFrame");
            Assert.AreEqual(Vector2.zero, outline.offsetMin);
            Assert.AreEqual(Vector2.zero, outline.offsetMax);
            Image[] grips = outline.Find("ResizeGrips").GetComponentsInChildren<Image>();
            Assert.That(grips, Has.Length.EqualTo(8));
            Assert.That(grips.All(grip => !grip.raycastTarget), Is.True);
            Vector2 right = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(new Vector2(rect.rect.xMax, rect.rect.center.y))
            );
            Assert.AreEqual(Vector2Int.right, target.GetResizeEdges(right + Vector2.right, null));
            Assert.That(
                target
                    .GetComponentsInChildren<RectTransform>(true)
                    .Any(child => child.name == "ResizeHandle" && child.gameObject.activeSelf),
                Is.False
            );
        }

        [Test]
        public void Render_CoordinateEditWithGuidesHidden_MovesTargetWithOutlineHidden()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Close button area"
            );
            ContentEditorArtworkEditTarget target = view.GetComponentInChildren<StatusWindowView>()
                .LayoutRegions[nameof(StatusWindowLayout.CloseButtonArea)]
                .Control.GetComponent<ContentEditorArtworkEditTarget>();
            Transform frame = target.transform.Find("ContentEditorArtworkHoverFrame");
            Toggle guides = view.GetComponentsInChildren<Toggle>()
                .Single(control => control.name == "ShowGuides");
            Assert.That(frame.gameObject.activeSelf, Is.True);
            guides.isOn = false;
            Assert.That(frame.gameObject.activeSelf, Is.False);

            RectInt expected = UILayout.GetSourceRect((RectTransform)target.transform);
            expected.x -= 5;
            TMP_InputField x = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "X")
                .GetComponentInChildren<TMP_InputField>();
            x.text = expected.x.ToString(CultureInfo.InvariantCulture);
            x.onEndEdit.Invoke(x.text);

            Assert.That(
                UILayout.GetSourceRect((RectTransform)target.transform),
                Is.EqualTo(expected)
            );
            Assert.That(frame.gameObject.activeSelf, Is.False);
            guides.isOn = true;
            Assert.That(frame.gameObject.activeSelf, Is.True);
        }

        [TestCase(nameof(StatusWindowLayout.InfoButtonArea))]
        [TestCase(nameof(StatusWindowLayout.CloseButtonArea))]
        public void Render_StatusButton_PreviewsItsAuthoredStates(string member)
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == ContentPackEditorField.FormatName(member)
            );
            StatusWindowView status = view.GetComponentInChildren<StatusWindowView>();
            RawImage button = (RawImage)status.LayoutRegions[member].Artwork;
            Texture normal = button.texture;
            Texture pressed = button.GetComponent<RawImagePressVisual>().PressedTexture;
            Texture[] states = view.GetComponentsInChildren<RawImage>()
                .Where(image =>
                    image.name.EndsWith("-Normal image", StringComparison.Ordinal)
                    || image.name.EndsWith("-Pressed image", StringComparison.Ordinal)
                    || image.name.EndsWith("-Disabled image", StringComparison.Ordinal)
                )
                .Select(image => image.texture)
                .ToArray();

            Assert.That(
                states,
                Is.EquivalentTo(
                    member == nameof(StatusWindowLayout.InfoButtonArea)
                        ? new[]
                        {
                            normal,
                            pressed,
                            status.GetDefaultButtonArtwork(info: true).Disabled,
                        }
                        : new[] { normal, pressed }
                )
            );
        }

        [Test]
        public void Render_StatusWindowDisabledPreview_DisablesOnlyTheInfoButton()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown states = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceState");

            states.value = states.options.FindIndex(option => option.text == "Disabled");

            StatusWindowView status = view.GetComponentInChildren<StatusWindowView>();
            Assert.That(
                (
                    (RawImage)
                        status.LayoutRegions[nameof(StatusWindowLayout.InfoButtonArea)].Artwork
                ).texture,
                Is.SameAs(status.GetDefaultButtonArtwork(info: true).Disabled)
            );
            Assert.That(
                (
                    (RawImage)
                        status.LayoutRegions[nameof(StatusWindowLayout.CloseButtonArea)].Artwork
                ).texture,
                Is.SameAs(status.GetDefaultButtonArtwork(info: false).Normal)
            );
        }

        [Test]
        public void SubmitField_StatusButtonPressedArtwork_ReplacesThePreviewTexture()
        {
            const string image = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement("Status", new XElement("BackgroundImagePath", image))
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Info button area"
            );
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control =>
                    control.Field.MemberName == nameof(WindowButtonImageTheme.DownImagePath)
                );

            field.GetComponentInChildren<TMP_InputField>(true).onEndEdit.Invoke(image);

            RawImage button = (RawImage)
                view.GetComponentInChildren<StatusWindowView>()
                    .LayoutRegions[nameof(StatusWindowLayout.InfoButtonArea)]
                    .Artwork;
            Assert.That(
                button.GetComponent<RawImagePressVisual>().PressedTexture,
                Is.SameAs(assets.GetTexture(image))
            );
        }

        [TestCase(nameof(StatusWindowLayout.InfoButtonArea))]
        [TestCase(nameof(StatusWindowLayout.CloseButtonArea))]
        public void Render_StatusButton_PointerPressChangesThePreviewAndReleaseRestoresIt(
            string member
        )
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            RawImage button = (RawImage)
                view.GetComponentInChildren<StatusWindowView>().LayoutRegions[member].Artwork;
            Texture normal = button.texture;
            Texture pressed = button.GetComponent<RawImagePressVisual>().PressedTexture;
            PointerEventData pointer = new(null) { button = PointerEventData.InputButton.Left };

            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            Assert.That(button.texture, Is.SameAs(pressed));

            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            Assert.That(button.texture, Is.SameAs(normal));
        }

        [Test]
        public void Render_SelectedGalaxyBackground_PrimaryDragMovesInItsLayoutCoordinates()
        {
            ContentEditorTreeNode faction = ConfigureMessageTheme("Alliance");
            ContentPackEditorRecord theme = faction.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            XDocument document = XDocument.Parse(theme.Catalog.Document.Text);
            XElement root = document.Descendants(nameof(FactionTheme)).Single();
            root.Element(nameof(FactionTheme.GalaxyBackground))?.Remove();
            root.Add(
                new XElement(
                    nameof(FactionTheme.GalaxyBackground),
                    new XElement("ImagePath", "Pack/Shared/Strategy/UI/Shell/galaxy-background")
                )
            );
            project.SetDocumentText(theme.Catalog.Document, document.ToString());
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            theme = navigation
                .Find("factions/Alliance")
                .RelatedRecords.Single(record => record.Kind == nameof(FactionTheme));
            view.SetInterfaceScope(theme.Key);
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Strategy view"))
            );
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            ContentEditorArtworkEditTarget background = preview
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(control => control.IsGalaxyBackdrop);
            RectTransform rect = (RectTransform)background.transform;
            Vector2Int original = new(
                int.Parse(background.Placements[0].XField.Value, CultureInfo.InvariantCulture),
                int.Parse(background.Placements[0].YField.Value, CultureInfo.InvariantCulture)
            );
            Vector3 corner = rect.TransformPoint(rect.rect.center);
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, corner);
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            EventSystem previous = EventSystem.current;
            GameObject eventObject = new("Preview events", typeof(EventSystem));
            EventSystem events = eventObject.GetComponent<EventSystem>();
            UIComponentTestHelper.InvokeLifecycle(events, "OnEnable");
            EventSystem.current = events;
            try
            {
                background.OnPointerClick(
                    new PointerEventData(events)
                    {
                        button = PointerEventData.InputButton.Left,
                        clickCount = 1,
                        position = start,
                    }
                );
                Assert.That(events.currentSelectedGameObject, Is.SameAs(background.gameObject));

                PointerEventData drag = new(events)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerDrag = background.gameObject,
                    pressPosition = start,
                    position = start,
                };
                preview.OnBeginDrag(drag);
                drag.position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    corner + rect.parent.TransformVector(new Vector3(6, -4, 0))
                );
                preview.OnDrag(drag);
                preview.OnEndDrag(drag);
            }
            finally
            {
                UIComponentTestHelper.InvokeLifecycle(events, "OnDisable");
                UnityEngine.Object.DestroyImmediate(eventObject);
                if (previous != null)
                    EventSystem.current = previous;
            }
            XElement position = theme
                .Element.Element(nameof(FactionTheme.GalaxyBackground))
                .Element(nameof(GalaxyBackground.SourcePosition));
            Assert.That(position, Is.Not.Null);
            Assert.That((int)position.Element("X"), Is.EqualTo(original.x + 6));
            Assert.That((int)position.Element("Y"), Is.EqualTo(original.y + 4));
        }

        [Test]
        public void Render_InterfaceRegionDrawOrder_AppliesToTheGameplayControl()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Header area");
            ContentEditorFieldView row = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.Caption == "Draw order");
            TMP_InputField order = row.GetComponentInChildren<TMP_InputField>();

            order.text = "-100";
            order.onEndEdit.Invoke(order.text);

            RectTransform header = view.GetComponentInChildren<StatusWindowView>()
                .LayoutRegions["HeaderArea"]
                .Control;
            Assert.That(
                header.GetComponent<InterfaceLayerBinding>().AppliedOrder,
                Is.EqualTo(-100)
            );
            Assert.That(header.GetSiblingIndex(), Is.Zero);
        }

        [Test]
        public void Render_StatusImageAreaDrawOrder_AppliesToTheVisibleImageContainer()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Image area");
            ContentEditorFieldView row = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.Caption == "Draw order");
            TMP_InputField order = row.GetComponentInChildren<TMP_InputField>();

            order.text = "-100";
            order.onEndEdit.Invoke(order.text);

            StatusWindowView status = view.GetComponentInChildren<StatusWindowView>();
            Transform images = status.transform.Find("Images");
            Assert.That(
                images.GetComponent<InterfaceLayerBinding>().AppliedOrder,
                Is.EqualTo(-100)
            );
            Assert.That(images.GetSiblingIndex(), Is.Zero);
        }

        [Test]
        public void Render_StatusWindow_PickerOffersBackgroundLayoutAndProducerLink()
        {
            const string image = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        nameof(StrategyWindowsTheme.Status),
                        new XElement(nameof(StatusWindowTheme.BackgroundImagePath), image),
                        new XElement(nameof(StatusWindowTheme.FleetBannerImagePath), image),
                        new XElement(nameof(StatusWindowTheme.FleetBannerEnrouteImagePath), image),
                        new XElement(nameof(StatusWindowTheme.FleetBannerDamagedImagePath), image),
                        new XElement(nameof(StatusWindowTheme.ShipyardImagePath), image),
                        new XElement(nameof(StatusWindowTheme.ConstructionImagePath), image),
                        new XElement(nameof(StatusWindowTheme.TrainingImagePath), image),
                        new XElement(nameof(StatusWindowTheme.EnrouteImagePath), image)
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");

            Assert.That(
                elements.options.Select(option => option.text),
                Is.SupersetOf(
                    new[]
                    {
                        "Background override",
                        "Header area",
                        "Name area",
                        "Image area",
                        "Text area",
                        "Info button area",
                        "Close button area",
                    }
                )
            );
        }

        [Test]
        public void Render_StatusWindow_LayoutPlacesDrawOrderBelowSizeWithoutScopeText()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Name area");
            var positions = view.GetComponentsInChildren<ContentEditorFieldView>()
                .ToDictionary(
                    control => control.Field.MemberName,
                    control => UILayout.GetSourceRect((RectTransform)control.transform).y
                );

            Assert.That(positions["Order"], Is.GreaterThan(positions["Height"]));
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                Has.None.Matches<string>(text =>
                    text == "Artwork" || text.StartsWith("Changes apply", StringComparison.Ordinal)
                )
            );
        }

        [Test]
        public void Render_StatusNameRegion_MatchesTheRenderedNameBounds()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            StatusWindowView status = view.GetComponentInChildren<StatusWindowView>();
            TMP_Text name = status
                .GetComponentsInChildren<TMP_Text>()
                .Single(text => text.name == "LabelTextField0");
            Assert.That(
                status.LayoutRegions[nameof(StatusWindowLayout.NameArea)].Bounds,
                Is.EqualTo(UILayout.GetSourceRect(name.rectTransform, status.transform))
            );
        }

        [Test]
        public void Render_FacilityBuildingCards_SelectAndResizeOnlyTheInventoryContainer()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.FacilitiesCategory,
                    new XElement(
                        "Facility",
                        new XElement(
                            "SelectionImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            ChooseInterfaceElement("Inventory title area");
            Canvas.ForceUpdateCanvases();
            var preview = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            var facility = preview.GetComponentInChildren<FacilityWindowView>();
            var cards = facility.GetComponentsInChildren<FacilityInventoryItemView>();
            Assert.That(cards, Is.Not.Empty);
            Assert.That(
                facility
                    .LayoutRegions[nameof(FacilityWindowLayout.InventoryArea)]
                    .Control.GetComponent<CanvasGroup>()
                    .blocksRaycasts,
                Is.False
            );
            Assert.That(
                cards
                    .SelectMany(card =>
                        card.GetComponentsInChildren<ContentEditorArtworkEditTarget>(true)
                    )
                    .Any(target => target.CanMove || target.CanResize),
                Is.False
            );
            Assert.That(
                GetInterfaceElementPicker()
                    .options.Any(option =>
                        option.text.Contains("Inventory item", StringComparison.OrdinalIgnoreCase)
                    ),
                Is.False
            );
            var rect = (RectTransform)cards[0].transform;
            var point = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
            preview.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 1,
                    position = point,
                    pressPosition = point,
                }
            );
            Assert.That(GetInterfaceElementPicker().captionText.text, Is.EqualTo("Inventory area"));
            Assert.That(
                facility
                    .transform.Find("InterfaceRegion-InventoryArea")
                    .GetComponent<ContentEditorArtworkEditTarget>()
                    .CanResize,
                Is.True
            );
        }

        [Test]
        public void Render_FacilityInventory_DoesNotInterceptClicksOnItsTabs()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.FacilitiesCategory,
                    new XElement(
                        "Facility",
                        new XElement(
                            "SelectionImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Inventory area");
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkEditTarget tab =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(control => control.name == "InterfaceRegion-ShipyardTabArea");
            RectTransform rect = (RectTransform)tab.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
            view.GetComponentInChildren<ContentEditorArtworkWindowPreview>()
                .OnPointerClick(
                    new PointerEventData(null)
                    {
                        button = PointerEventData.InputButton.Left,
                        position = point,
                        pressPosition = point,
                        clickCount = 1,
                    }
                );
            Assert.That(elements.captionText.text, Is.EqualTo("Shipyard tab area"));
        }

        [TestCase("Missions", "Missions")]
        [TestCase("Fleet window", "Fleet")]
        [TestCase(ContentEditorContentSections.FacilitiesCategory, "Facility")]
        public void Render_WindowTitle_MovesTheSharedHeaderWithoutChangingTheFactionTheme(
            string category,
            string window
        )
        {
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                category,
                new XElement(
                    window,
                    new XElement(
                        window == "Fleet" ? "BannerImagePath" : "SelectionImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            ContentPackEditorRecord theme = page.RelatedRecords.Single(record =>
                record.Catalog.Faction == "Alliance"
            );
            XDocument document = XDocument.Parse(theme.Catalog.Document.Text);
            document
                .Descendants(nameof(FactionTheme))
                .Single()
                .Add(
                    new XElement(
                        nameof(FactionTheme.WindowTitleTheme),
                        new XElement(
                            "ActiveImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                );
            project.SetDocumentText(theme.Catalog.Document, document.ToString());
            string before = theme.Catalog.Document.Text;
            SelectPage(page);
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Title bar (shared)"
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (ContentEditorArtworkPlacementChange change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };
            PlanetWindowHeader header = view.GetComponentInChildren<PlanetWindowHeader>();
            RectInt origin = UILayout.GetSourceRect(header.Title.rectTransform);
            Assert.That(
                header
                    .Title.GetComponent<ContentEditorArtworkEditTarget>()
                    .Nudge(new Vector2Int(2, 3)),
                Is.True
            );
            RenderForm();
            Assert.That(
                UILayout
                    .GetSourceRect(
                        view.GetComponentInChildren<PlanetWindowHeader>().Title.rectTransform
                    )
                    .position,
                Is.EqualTo(origin.position + new Vector2Int(2, 3))
            );
            Assert.That(
                page.RelatedRecords.Single(record =>
                    record.Catalog.Faction == "Alliance"
                ).Catalog.Document.Text,
                Is.EqualTo(before)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_InterfaceRegion_ResizesOnlyTheGrabbedEdges(bool leftEdge)
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Header area");
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            ContentEditorArtworkEditTarget target =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(target => target.name == "InterfaceRegion-HeaderArea");
            RectTransform rect = (RectTransform)target.transform;
            RectInt before = UILayout.GetSourceRect(rect);
            Vector3 grab = rect.TransformPoint(
                leftEdge
                    ? new Vector3(rect.rect.xMin + 2, rect.rect.center.y)
                    : new Vector3(rect.rect.xMax - 2, rect.rect.yMin + 2)
            );
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, grab);
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = target.gameObject,
                pressPosition = start,
                position = start,
            };
            IReadOnlyList<ContentEditorArtworkPlacementChange> changes = null;
            view.ArtworkPlacementSubmitted += submitted => changes = submitted;

            preview.OnBeginDrag(drag);
            drag.position = RectTransformUtility.WorldToScreenPoint(
                null,
                grab + rect.TransformVector(new Vector3(6, -4, 0))
            );
            preview.OnDrag(drag);
            preview.OnEndDrag(drag);

            Assert.That(changes, Is.Not.Null);
            Assert.That(
                changes.Select(change => (change.Field.MemberName, change.Value)),
                Is.EquivalentTo(
                    leftEdge
                        ? new[] { ("X", before.x + 6), ("Width", before.width - 6) }
                        : new[] { ("Width", before.width + 6), ("Height", before.height + 4) }
                )
            );
        }

        [TestCase(-1, 0)]
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        public void PreviewMove_ProportionalResize_KeepsTheOppositeEdgeOrCenterFixed(
            int xEdge,
            int yEdge
        )
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Name area");
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkEditTarget target =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(control => control.name == "InterfaceRegion-NameArea");
            RectTransform rect = (RectTransform)target.transform;
            RectInt before = UILayout.GetSourceRect(rect);
            Vector2 grab = new(
                xEdge < 0 ? rect.rect.xMin + 2
                    : xEdge > 0 ? rect.rect.xMax - 2
                    : rect.rect.center.x,
                yEdge > 0 ? rect.rect.yMin + 2 : rect.rect.center.y
            );
            Assert.That(
                target.BeginMove(
                    new PointerEventData(null)
                    {
                        pressPosition = RectTransformUtility.WorldToScreenPoint(
                            null,
                            rect.TransformPoint(grab)
                        ),
                    }
                ),
                Is.True
            );
            Vector2Int delta = new(xEdge * before.width, yEdge * before.height);

            target.PreviewMove(delta, preserveAspect: true);

            RectInt actual = UILayout.GetSourceRect(rect);
            Assert.That(actual.size, Is.EqualTo(before.size * 2));
            Assert.That(
                actual.x,
                Is.EqualTo(
                    xEdge < 0 ? before.x - before.width
                    : xEdge == 0 ? before.x - before.width / 2
                    : before.x
                )
            );
            Assert.That(actual.y, Is.EqualTo(yEdge == 0 ? before.y - before.height / 2 : before.y));
        }

        [Test]
        public void CompleteMove_ReleasingAspectModifier_ResizesOnlyTheGrabbedEdge()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    "Status window",
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Name area");
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkEditTarget target =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(control => control.name == "InterfaceRegion-NameArea");
            RectTransform rect = (RectTransform)target.transform;
            RectInt before = UILayout.GetSourceRect(rect);
            Vector2 position = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(new Vector2(rect.rect.xMax - 2, rect.rect.center.y))
            );
            Assert.IsTrue(
                target.BeginMove(new PointerEventData(null) { pressPosition = position })
            );
            Vector2Int delta = new(before.width, 0);
            target.PreviewMove(delta, preserveAspect: true);

            var changes = target.CompleteMove(delta, preserveAspect: false);

            Assert.That(
                changes.Select(change => (change.Field.MemberName, change.Value)),
                Is.EquivalentTo(new[] { ("Width", before.width * 2) })
            );
        }

        [Test]
        public void Render_SharedEncyclopediaArrow_MovesSavesAndUndoesWithoutChangingFactionThemes()
        {
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                "Encyclopedia",
                new XElement(
                    "Encyclopedia",
                    new XElement(
                        "OverlayFrameImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            string[] themeTexts = page
                .RelatedRecords.Select(record => record.Catalog.Document.Text)
                .ToArray();
            SelectPage(page);
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Next button (shared)"
            );
            ContentEditorArtworkEditTarget target = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "DetailNextButtonImage")
                .GetComponent<ContentEditorArtworkEditTarget>();
            Assert.That(target, Is.Not.Null);
            RectInt origin = UILayout.GetSourceRect((RectTransform)target.transform);
            ContentPackEditorRecord pack = page.Record;
            Assert.That(
                pack.Element.Element(nameof(ContentPackDefinition.EncyclopediaWindowLayout)),
                Is.Null
            );
            view.ArtworkPlacementSubmitted += changes =>
            {
                using (project.BeginEdit("Move interface artwork"))
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
            };
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(text => text.text == "Changes apply to all factions."),
                Is.True
            );

            Assert.That(target.Nudge(new Vector2Int(-12, 8)), Is.True);

            XElement point = XDocument
                .Parse(pack.Catalog.Document.Text)
                .Descendants(nameof(EncyclopediaWindowLayout.NextButton))
                .Single();
            Assert.That((int)point.Element("X"), Is.EqualTo(origin.x - 12));
            Assert.That((int)point.Element("Y"), Is.EqualTo(origin.y + 8));
            CollectionAssert.AreEqual(
                themeTexts,
                page.RelatedRecords.Select(record => record.Catalog.Document.Text)
            );
            Assert.That(project.Undo(), Is.True);
            Assert.That(
                XDocument
                    .Parse(pack.Catalog.Document.Text)
                    .Root.Element(nameof(ContentPackDefinition.EncyclopediaWindowLayout)),
                Is.Null
            );
            Assert.That(project.Redo(), Is.True);
            ContentPackEditorStorage.Save(project);
            using (
                ContentPackEditorProject reopened = ContentPackEditorStorage.OpenFolder(
                    TestContent.Pack.ContentRootPath,
                    project.PackRootPath
                )
            )
                Assert.That(
                    reopened.Definition.EncyclopediaWindowLayout.NextButton.X,
                    Is.EqualTo(origin.x - 12)
                );
        }

        [Test]
        public void Render_WindowTitleBars_ShowsBothTitleStatesWithoutEditingTheDocument()
        {
            ContentEditorTreeNode faction = ConfigureMessageTheme("Alliance");
            ContentPackEditorRecord theme = faction.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            XDocument document = XDocument.Parse(theme.Catalog.Document.Text);
            XElement element = document.Descendants(nameof(FactionTheme)).Single();
            const string image = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            element.Add(
                new XElement(
                    "WindowTitleTheme",
                    new XElement("ActiveImagePath", image),
                    new XElement("InactiveImagePath", image)
                )
            );
            element.Add(
                new XElement(
                    "StrategyCheckboxTheme",
                    new XElement("FrameImagePath", image),
                    new XElement("CheckMarkImagePath", image)
                )
            );
            element.Add(new XElement("SavedGameSlotIconImagePath", image));
            project.SetDocumentText(theme.Catalog.Document, document.ToString());
            string before = theme.Catalog.Document.Text;
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            view.SetInterfaceScope(theme.Key);

            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey("Window title bars")
                )
            );

            Transform examples = view.GetComponentsInChildren<RectTransform>()
                .Single(rect => rect.name == "WindowTitlePreview");
            Assert.That(examples.GetComponentsInChildren<RawImage>(), Has.Length.EqualTo(2));
            Assert.That(
                examples
                    .GetComponentsInChildren<RawImage>()
                    .All(graphic => graphic.texture == assets.GetTexture(image)),
                Is.True
            );
            Assert.That(theme.Catalog.Document.Text, Is.EqualTo(before));
        }

        [TestCase("CloseButton")]
        [TestCase("TopicButton")]
        [TestCase("IndexButton")]
        public void Render_EncyclopediaCommand_CreatesAnUndoableLayoutOnlyWhenMoved(string command)
        {
            const string image = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                "Encyclopedia",
                new XElement(
                    "Encyclopedia",
                    new XElement(
                        command,
                        new XElement("UpImagePath", image),
                        new XElement("DownImagePath", image),
                        new XElement("DisabledImagePath", image)
                    )
                )
            );
            ContentPackEditorRecord theme = page.RelatedRecords.Single(record =>
                record.Catalog.Faction == "Alliance"
            );
            string before = theme.Catalog.Document.Text;
            view.ArtworkPlacementSubmitted += changes =>
            {
                using (project.BeginEdit("Move interface artwork"))
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
            };
            SelectPage(page);
            ContentEditorArtworkEditTarget target =
                view.GetComponentInChildren<EncyclopediaWindowView>()
                    .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .First(control =>
                        control.Fields.Any(field => field.Container?.Name == command)
                    );
            RectInt origin = UILayout.GetSourceRect((RectTransform)target.transform);
            Assert.That(theme.Catalog.Document.Text, Is.EqualTo(before));

            Assert.That(target.Nudge(new Vector2Int(-8, 6)), Is.True);

            XElement layout = XDocument
                .Parse(theme.Catalog.Document.Text)
                .Descendants(command)
                .Single()
                .Element("SourceLayout");
            Assert.That((int)layout.Element("X"), Is.EqualTo(origin.x - 8));
            Assert.That((int)layout.Element("Y"), Is.EqualTo(origin.y + 6));
            Assert.That((int)layout.Element("Width"), Is.EqualTo(origin.width));
            Assert.That((int)layout.Element("Height"), Is.EqualTo(origin.height));
            RenderForm();
            RawImage moved = view.GetComponentInChildren<EncyclopediaWindowView>()
                .GetComponentsInChildren<RawImage>()
                .First(graphic =>
                    graphic
                        .GetComponent<ContentEditorArtworkEditTarget>()
                        ?.Fields.Any(field => field.Container?.Name == command) == true
                );
            Assert.That(
                UILayout.GetSourceRect(moved.rectTransform).position,
                Is.EqualTo(new Vector2Int(origin.x - 8, origin.y + 6))
            );
            Assert.That(project.Undo(), Is.True);
            Assert.That(theme.Catalog.Document.Text, Is.EqualTo(before));
            RenderForm();
            Assert.That(UILayout.GetSourceRect(moved.rectTransform), Is.EqualTo(origin));
        }

        [Test]
        public void Render_InterfaceWorkspace_LeavingRestoresTheOrdinaryInspector()
        {
            ConfigureMessageTheme("Alliance");
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );

            SelectPage(navigation.Find("factions/Alliance"));

            ScrollAreaView properties = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            Assert.That(
                UILayout.GetSourceRect(properties.ScrollRoot).position,
                Is.EqualTo(Vector2Int.zero)
            );
            Assert.That(view.transform.Find("InterfaceWorkspace").gameObject.activeSelf, Is.False);
        }

        [Test]
        public void Render_ConstructionPageWithoutAuthoredLayout_OpensTheBuildDialogDirectly()
        {
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                ContentEditorContentSections.ConstructionCategory,
                new XElement(
                    "Facility",
                    new XElement(
                        "ControlTab",
                        new XElement(
                            "ActiveImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            Assert.That(page.Caption, Is.EqualTo("Construction window"));

            SelectPage(page);

            Assert.That(view.GetComponentInChildren<ConstructionWindowView>(), Is.Not.Null);
            Assert.That(view.GetComponentInChildren<FacilityWindowView>(), Is.Null);
            Assert.That(
                view.GetComponentsInChildren<TMP_Dropdown>()
                    .Any(control => control.name == "InterfacePanel"),
                Is.False
            );
        }

        [Test]
        public void Render_InterfaceControl_SingleClickSelectsItsStatesAndKeepsItsOutline()
        {
            const string advice = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            const string arrivals = "Pack/Factions/Alliance/Strategy/Messages/Images/units-arrive";
            SelectPage(
                ConfigureInterfaceWindow(
                    "Defense window",
                    new XElement(
                        "Defense",
                        new XElement(
                            "PersonnelTab",
                            new XElement("ActiveImagePath", advice),
                            new XElement("InactiveImagePath", advice)
                        ),
                        new XElement(
                            "TroopTab",
                            new XElement("ActiveImagePath", arrivals),
                            new XElement("InactiveImagePath", arrivals)
                        )
                    )
                )
            );
            ContentEditorArtworkEditTarget target = view.GetComponentInChildren<DefenseWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "RegimentsTabButtonImage")
                .GetComponent<ContentEditorArtworkEditTarget>();
            Assert.That(target, Is.Not.Null);

            RectTransform rect = (RectTransform)target.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
            target.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 1,
                    position = point,
                }
            );

            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(field => field.Field.IsMedia)
                    .All(field => field.Field.XmlElement.Parent.Name.LocalName == "TroopTab"),
                Is.True
            );
            target.OnDeselect(new BaseEventData(null));
            Assert.That(
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Single(control => control.name == "InterfaceRegion-TroopTabArea")
                    .transform.Find("ContentEditorArtworkHoverFrame")
                    .gameObject.activeSelf,
                Is.True
            );
        }

        [Test]
        public void Render_FacilityTrainingCard_StaysSelectedAfterThePointerLeaves()
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.FacilitiesCategory,
                    new XElement(
                        "Facility",
                        new XElement(
                            "SelectionImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            Canvas.ForceUpdateCanvases();
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            const string targetName = "InterfaceRegion-TrainingLaneArea";
            var target = preview
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(control => control.name == targetName);
            RectTransform rect = (RectTransform)target.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
            PointerEventData pointer = new(null)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 1,
                position = point,
            };

            preview.OnPointerClick(pointer);
            preview.OnPointerExit(pointer);

            var selected = preview
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(control => control.name == targetName);
            Assert.That(selected.IsEditorSelected, Is.True);
        }

        [TestCase("Increment button area", "ui_strategyview_construction_increment_button")]
        [TestCase("Ok button area", "ui_strategyview_construction_ok_button")]
        public void Render_ConstructionButtonSelected_ShowsItsBuiltInArtwork(
            string caption,
            string imageName
        )
        {
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.ConstructionCategory,
                    new XElement(
                        "Facility",
                        new XElement(
                            "SelectionImagePath",
                            "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                        )
                    )
                )
            );
            MenuDropdown elements = view.GetComponentsInChildren<MenuDropdown>()
                .Single(control => control.name == "InterfaceElement");
            int index = elements.options.FindIndex(option => option.text == caption);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));

            elements.value = index;

            Assert.That(
                elements.captionImage.sprite?.texture,
                Is.SameAs(assets.GetTexture("Application/Strategy/UI/Windows/" + imageName))
            );
        }

        [TestCase("systems", "Planetary System Finder")]
        [TestCase("fleets", "Fleet Finder")]
        [TestCase("ships", "Ship Finder")]
        [TestCase("troops", "Troop Finder")]
        [TestCase("officers", "Personnel Finder")]
        [TestCase("special forces", "Special Forces Finder")]
        public void Render_FinderPage_OpensTheGameplayModeDirectly(string subject, string title)
        {
            ConfigureInterfaceWindow(
                ContentEditorContentSections.FinderCategory,
                new XElement(
                    "Finder",
                    new XElement(
                        "OverlayFrameImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());

            SelectPage(
                navigation
                    .Find("interfaces")
                    .Children.Single(node => node.Caption == $"Finder window ({subject})")
            );

            Assert.That(
                view.GetComponentsInChildren<TMP_Dropdown>()
                    .Any(control => control.name == "InterfacePanel"),
                Is.False
            );
            FinderWindowView finder = view.GetComponentInChildren<FinderWindowView>();
            Assert.That(
                finder.GetComponentsInChildren<TMP_Text>().Any(label => label.text == title),
                Is.True
            );
        }

        [TestCase("systems")]
        [TestCase("fleets")]
        [TestCase("ships")]
        [TestCase("troops")]
        [TestCase("officers")]
        [TestCase("special forces")]
        public void Render_FinderPage_KeepsTheElementPickerClickable(string subject)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation
                    .Find("interfaces")
                    .Children.Single(node => node.Caption == $"Finder window ({subject})")
            );
            Canvas.ForceUpdateCanvases();

            Graphic picker = GetInterfaceElementPicker().targetGraphic;
            RectTransform rect = picker.rectTransform;
            Vector2 center = RectTransformUtility.WorldToScreenPoint(
                null,
                rect.TransformPoint(rect.rect.center)
            );
            Assert.That(picker.Raycast(center, null), Is.True);
        }

        [TestCase("systems", false, 5, 1)]
        [TestCase("fleets", false, 3, 1)]
        [TestCase("ships", false, 3, 1)]
        [TestCase("troops", false, 2, 0)]
        [TestCase("officers", false, 2, 0)]
        [TestCase("special forces", false, 2, 0)]
        [TestCase("fleets", true, 4, 1)]
        [TestCase("officers", true, 3, 0)]
        public void Render_FinderFactions_ShowsOrderedFactionTabs(
            string subject,
            bool addFaction,
            int expectedTabs,
            int firstFactionTab
        )
        {
            ConfigureInterfaceWindow(
                ContentEditorContentSections.FinderCategory,
                new XElement("Finder")
            );
            string additionalFaction = null;
            if (addFaction)
            {
                additionalFaction = project.AddFaction().ID;
                ContentPackEditorDocument manifest = project.Documents.Single(document =>
                    document.Address == "Pack/pack.xml"
                );
                XDocument definition = XDocument.Parse(manifest.Text);
                XElement declarations = definition.Root.Element("FactionPaths");
                declarations.ReplaceNodes(
                    declarations
                        .Elements()
                        .Reverse()
                        .Select(element => new XElement(element))
                        .ToArray()
                );
                project.SetDocumentText(manifest, definition.ToString());
            }
            string[] artwork =
            {
                "Pack/Factions/Alliance/Strategy/Messages/Images/advice",
                "Pack/Factions/Empire/Strategy/Messages/Images/advice",
                "Application/Strategy/UI/Windows/ui_strategyview_open_location_button",
            };
            var paths = project
                .GetFactionOptions()
                .Keys.Select((id, index) => (id, path: artwork[index]))
                .ToDictionary(item => item.id, item => item.path);
            foreach (string id in paths.Keys)
            {
                ContentPackEditorRecord theme = project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Single(record =>
                        record.Kind == nameof(FactionTheme)
                        && record.Element.Element("FactionInstanceID")?.Value == id
                    );
                XDocument xml = XDocument.Parse(theme.Catalog.Document.Text);
                XElement definition = xml.Descendants(nameof(FactionTheme)).Single();
                XElement strategy = definition.Element("StrategyWindows");
                if (strategy == null)
                {
                    strategy = new XElement("StrategyWindows");
                    definition.Add(strategy);
                }
                strategy.Element("Finder")?.Remove();
                strategy.Add(
                    new XElement(
                        "Finder",
                        new XElement(
                            "SystemsButton",
                            new XElement("UpImagePath", paths[id]),
                            new XElement("DownImagePath", paths[id])
                        ),
                        new XElement(
                            "AllSystemsButton",
                            new XElement(
                                "DownImagePath",
                                "Pack/Shared/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-all-systems-button-pressed"
                            )
                        ),
                        new XElement(
                            "NeutralSystemsButton",
                            new XElement(
                                "UpImagePath",
                                "Pack/Shared/Strategy/UI/Windows/Finder/finder-window-systems-button-up"
                            )
                        ),
                        new XElement(
                            "UnexploredSystemsButton",
                            new XElement(
                                "UpImagePath",
                                "Pack/Shared/Strategy/UI/Windows/Finder/finder-window-unexplored-systems-button-up"
                            )
                        )
                    )
                );
                project.SetDocumentText(theme.Catalog.Document, xml.ToString());
            }
            ContentPackEditorRecord selectedTheme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == nameof(FactionTheme)
                    && record.Element.Element("FactionInstanceID")?.Value == "FNEMP1"
                );
            view.SetInterfaceScope(selectedTheme.Key);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());

            SelectPage(
                navigation
                    .Find("interfaces")
                    .Children.Single(node => node.Caption == $"Finder window ({subject})")
            );

            RawImage[] tabs = view.GetComponentInChildren<FinderWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Where(image =>
                    image.name.StartsWith("TabSlot", StringComparison.Ordinal)
                    && image.name.EndsWith("ButtonImage", StringComparison.Ordinal)
                )
                .OrderBy(image => image.name, StringComparer.Ordinal)
                .ToArray();
            Assert.That(tabs, Has.Length.EqualTo(expectedTabs));
            Assert.That(
                GetInterfaceElementPicker().options.Any(option => option.text.Contains("Tab slot")),
                Is.False,
                "Reused tab slots must not appear as independent layout controls."
            );
            string[] factionOrder = addFaction
                ? new[] { "FNEMP1", additionalFaction, "FNALL1" }
                : new[] { "FNEMP1", "FNALL1" };
            for (int index = 0; index < factionOrder.Length; index++)
                Assert.That(
                    tabs[firstFactionTab + index].texture,
                    Is.SameAs(assets.GetTexture(paths[factionOrder[index]]))
                );
        }

        [Test]
        public void Render_FinderTabsWithSharedArtwork_DragMovesTheOwningFactionTab()
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "finder-tabs"),
                "finder-tabs-test",
                "Finder tabs test",
                "1.0.0"
            );
            var themes = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == nameof(FactionTheme))
                .ToArray();
            ContentPackEditorRecord alliance = themes.Single(record =>
                record.Catalog.Faction == "Alliance"
            );
            ContentPackEditorRecord empire = themes.Single(record =>
                record.Catalog.Faction == "Empire"
            );
            ContentPackEditorField allianceTab = alliance
                .GetFields()
                .Single(field =>
                    field.Container?.Name == nameof(FinderWindowTheme.SystemsButton)
                    && field.Container.Parent?.Name == nameof(StrategyWindowsTheme.Finder)
                    && field.MemberName == nameof(WindowButtonImageTheme.UpImagePath)
                );
            ContentPackEditorField empireTab = empire
                .GetFields()
                .Single(field =>
                    field.Container?.Name == nameof(FinderWindowTheme.SystemsButton)
                    && field.Container.Parent?.Name == nameof(StrategyWindowsTheme.Finder)
                    && field.MemberName == nameof(WindowButtonImageTheme.UpImagePath)
                );
            project.SetField(empireTab, allianceTab.Value);
            view.SetInterfaceScope(alliance.Key);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.FinderCategory
                    )
                )
            );
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            FinderWindowView finder = preview.GetComponentInChildren<FinderWindowView>();
            RawImage rival = finder
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "TabSlot2ButtonImage");
            Canvas.ForceUpdateCanvases();
            Vector2Int original = UILayout.GetSourceRect(rival.rectTransform).position;
            Vector3 point = rival.rectTransform.TransformPoint(rival.rectTransform.rect.center);
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, point);
            Vector2 end = RectTransformUtility.WorldToScreenPoint(
                null,
                point + rival.rectTransform.TransformVector(new Vector3(6, -3, 0))
            );
            PointerEventData gesture = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pressPosition = start,
                position = start,
            };
            view.ArtworkPlacementSubmitted += changes =>
            {
                using (project.BeginEdit("Move Finder tab"))
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
            };

            preview.OnBeginDrag(gesture);
            gesture.position = end;
            preview.OnDrag(gesture);
            preview.OnEndDrag(gesture);

            XElement layout = empireTab.Container.Element(
                nameof(WindowButtonImageTheme.SourceLayout)
            );
            Assert.That(layout, Is.Not.Null);
            Assert.That((int)layout.Element(nameof(SourceRectLayout.X)), Is.EqualTo(6));
            Assert.That((int)layout.Element(nameof(SourceRectLayout.Y)), Is.EqualTo(3));
            Assert.That(
                allianceTab.Container.Element(nameof(WindowButtonImageTheme.SourceLayout)),
                Is.Null
            );
            RenderForm();
            Assert.That(GetInterfaceElementPicker().captionText.text, Is.EqualTo("Empire tab"));
            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(row => row.Field.MemberName == nameof(SourceRectLayout.X))
                    .Field.Value,
                Is.EqualTo("6")
            );
            Assert.That(
                UILayout.GetSourceRect(rival.rectTransform).position,
                Is.EqualTo(original + new Vector2Int(6, 3))
            );
        }

        [TestCase("systems", "TargetButton", "LayoutTargetButtonImage", "UpImagePath")]
        [TestCase("fleets", "ShipButton", "LayoutShipButtonImage", "UpImagePath")]
        [TestCase("ships", "ShipButton", "LayoutShipButtonImage", "DownImagePath")]
        [TestCase("officers", "PersonnelButton", "LayoutShipButtonImage", "DownImagePath")]
        [TestCase(
            "special forces",
            "SpecialForcesButton",
            "LayoutFleetButtonImage",
            "DownImagePath"
        )]
        [TestCase("encyclopedia", "TopicButton", "LayoutTopicButtonImage", "UpImagePath")]
        [TestCase("encyclopedia", "PersonnelButton", "PersonnelTabButtonImage", "UpImagePath")]
        [TestCase("ships", "ShipButton", "LayoutShipButtonImage", "UpImagePath", true)]
        [TestCase("fleets", "ShipButton", "LayoutShipButtonImage", "DownImagePath", true)]
        [TestCase(
            "officers",
            "PersonnelButton",
            "LayoutShipButtonImage",
            "UpImagePath",
            true,
            true
        )]
        [TestCase(
            "systems",
            "TargetButton",
            "LayoutTargetButtonImage",
            "DownImagePath",
            true,
            true
        )]
        [TestCase("systems", "AllSystemsButton", "TabSlot0ButtonImage", "UpImagePath", true)]
        [TestCase("encyclopedia", "TopicButton", "LayoutTopicButtonImage", "DownImagePath", true)]
        [TestCase(
            "encyclopedia",
            "PersonnelButton",
            "PersonnelTabButtonImage",
            "DownImagePath",
            true
        )]
        public void Render_FinderButtonsSharingArtwork_BindsTheDisplayedCommandAndState(
            string page,
            string member,
            string imageName,
            string state,
            bool singleState = false,
            bool emptyPath = false
        )
        {
            const string picture = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            XElement ButtonImages(string name) =>
                new(
                    name,
                    new XElement("UpImagePath", picture),
                    new XElement("DownImagePath", picture)
                );
            bool encyclopedia = page == "encyclopedia";
            XElement button = ButtonImages(member);
            if (singleState)
            {
                XElement unused = button.Elements().Single(image => image.Name != state);
                if (emptyPath)
                    unused.Value = string.Empty;
                else
                    unused.Remove();
            }
            ConfigureInterfaceWindow(
                encyclopedia ? "Encyclopedia" : ContentEditorContentSections.FinderCategory,
                new XElement(
                    encyclopedia ? "Encyclopedia" : "Finder",
                    ButtonImages("CloseButton"),
                    button
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation
                    .Find("interfaces")
                    .Children.Single(node => node.Caption == $"Finder window ({page})")
            );

            var target = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>()
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(control => control.name.EndsWith(imageName, StringComparison.Ordinal));
            Assert.That(target.Field.Container.Name.LocalName, Is.EqualTo(member));
            Assert.That(target.Field.MemberName, Is.EqualTo(state));
            Assert.That(
                target.GetComponent<RawImage>().texture,
                Is.SameAs(assets.GetTexture(picture))
            );
            Assert.That(target.CanMove && target.CanResize, Is.True);
        }

        [TestCase(ContentEditorContentSections.FinderCategory, "Finder", "TwoButtonStripImagePath")]
        [TestCase("Encyclopedia", "Encyclopedia", "ButtonStripImagePath")]
        public void Render_FinderStripSharingFrameArtwork_KeepsItsOwnPlacement(
            string category,
            string window,
            string strip
        )
        {
            const string picture = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            SelectPage(
                ConfigureInterfaceWindow(
                    category,
                    new XElement(
                        window,
                        new XElement("OverlayFrameImagePath", picture),
                        new XElement(strip, picture)
                    )
                )
            );

            var target = view.GetComponentInChildren<ContentEditorArtworkWindowPreview>()
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(control => control.name == "ButtonStripImage");
            Assert.That(target.Field.MemberName, Is.EqualTo(strip));
            Assert.That(target.CanMove && target.CanResize, Is.True);
        }

        [TestCase("FourButtonLayoutShipButtonImage", "ShipButton")]
        [TestCase("TabSlot0ButtonImage", "AllSystemsButton")]
        public void Render_FinderWithoutButtonArtwork_MovingTheButtonOnlyWritesItsLayout(
            string imageName,
            string member
        )
        {
            ConfigureInterfaceWindow(
                ContentEditorContentSections.FinderCategory,
                new XElement("Finder")
            );
            // A runtime build strips the development textures. Supply a known prefab default.
            var image = view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                .Single(surface => surface.name == "ArtworkWindowPreview")
                .GetComponentInChildren<FinderWindowView>(true)
                .GetComponentsInChildren<RawImage>(true)
                .Single(item => item.name == imageName);
            image.GetComponent<RawImagePressVisual>().SetTextures(Texture2D.whiteTexture, null);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("interfaces/surfaces/finder/fleet-finder"));
            Assert.That(image.gameObject.activeInHierarchy, Is.True);
            Assert.That(image.texture, Is.SameAs(Texture2D.whiteTexture));
            var button = image.GetComponent<ContentEditorArtworkEditTarget>();
            ContentPackEditorDocument theme = button.Field.Document;
            view.ArtworkPlacementSubmitted += changes =>
            {
                foreach (var change in changes)
                    project.SetField(
                        change.Field,
                        change.Value.ToString(CultureInfo.InvariantCulture)
                    );
            };

            Assert.That(button.Nudge(Vector2Int.left), Is.True);
            XElement document = XElement.Parse(theme.Text);
            Assert.That(
                document.Descendants("Finder").Single().Element(member)?.Element("SourceLayout"),
                Is.Not.Null
            );
            Assert.That(document.Descendants("InterfaceLayer"), Is.Empty);
        }

        [Test]
        public void Render_FinderPageWithGalaxyMapFilters_ListsOnlyFinderArtwork()
        {
            ConfigureGalacticInformationDisplay();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.FinderCategory
                    )
                )
            );

            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");

            Assert.That(
                elements.options.Select(option => option.text),
                Does.Contain("Overlay frame image").And.Not.Contain("Popular support icon")
            );
        }

        [Test]
        public void Render_ShipFinderBackground_UsesTheShipBackgroundField()
        {
            const string system =
                "Pack/Shared/Strategy/UI/Windows/Finder/finder-window-system-finder-background";
            const string ship =
                "Pack/Factions/Alliance/Strategy/UI/Windows/Finder/finder-window-ship-finder-background";
            ConfigureInterfaceWindow(
                ContentEditorContentSections.FinderCategory,
                new XElement(
                    nameof(StrategyWindowsTheme.Finder),
                    new XElement(nameof(FinderWindowTheme.SystemFinderBackgroundImagePath), system),
                    new XElement(nameof(FinderWindowTheme.ShipFinderBackgroundImagePath), ship)
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation
                    .Find("interfaces")
                    .Children.Single(node => node.Caption == "Finder window (ships)")
            );

            RawImage background = view.GetComponentInChildren<FinderWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "BackgroundImage");

            Assert.That(background.texture, Is.SameAs(assets.GetTexture(ship)));
            Assert.That(
                background.GetComponent<ContentEditorArtworkEditTarget>().Field.MemberName,
                Is.EqualTo(nameof(FinderWindowTheme.ShipFinderBackgroundImagePath))
            );
        }

        [Test]
        public void Render_CombatResultsAssaultSelected_ShowsTheAssaultArtworkInTheResultFrame()
        {
            const string frame = "Pack/Factions/Alliance/Strategy/UI/Combat/tactical-result-frame";
            const string assault = "Pack/Factions/Alliance/Strategy/Messages/Images/assault";
            SelectPage(
                ConfigureInterfaceWindow(
                    ContentEditorContentSections.CombatResultsCategory,
                    new XElement(
                        nameof(StrategyWindowsTheme.BattleAlert),
                        new XElement(nameof(BattleAlertWindowTheme.ResultFrameImagePath), frame),
                        new XElement(
                            nameof(BattleAlertWindowTheme.PlanetaryAssaultImagePath),
                            assault
                        )
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Planetary assault image"
            );

            RawImage[] images = view.GetComponentInChildren<BattleAlertWindowView>()
                .GetComponentsInChildren<RawImage>();

            Assert.That(
                images.Single(image => image.name == "FrameImage").texture,
                Is.SameAs(assets.GetTexture(frame))
            );
            Assert.That(
                images.Single(image => image.name == "PanelBackgroundImage").texture,
                Is.SameAs(assets.GetTexture(assault))
            );
        }

        [TestCase(
            nameof(BattleAlertWindowTheme.PlanetaryResultCapitalShipsLayout),
            BattleResultCategory.CapitalShips
        )]
        [TestCase(
            nameof(BattleAlertWindowTheme.PlanetaryResultStarfightersLayout),
            BattleResultCategory.Starfighters
        )]
        [TestCase(
            nameof(BattleAlertWindowTheme.PlanetaryResultManufacturingLayout),
            BattleResultCategory.Manufacturing
        )]
        [TestCase(
            nameof(BattleAlertWindowTheme.PlanetaryResultDefenseLayout),
            BattleResultCategory.Defense
        )]
        [TestCase(
            nameof(BattleAlertWindowTheme.PlanetaryResultTroopsLayout),
            BattleResultCategory.Troops
        )]
        [TestCase(
            nameof(BattleAlertWindowTheme.PlanetaryResultPersonnelLayout),
            BattleResultCategory.Personnel
        )]
        public void Render_PlanetaryResultTabLayoutSelected_UpdatesItsPositionInThePreview(
            string layoutMember,
            BattleResultCategory category
        )
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "planetary-result-tabs"),
                "planetary-result-tabs",
                "Planetary result tabs",
                "1.0.0"
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.CombatResultsCategory
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            int index = elements.options.FindIndex(option =>
                option.text == ContentPackEditorField.FormatName(layoutMember)
            );
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            elements.value = index;
            BattleAlertWindowView battle = view.GetComponentInChildren<BattleAlertWindowView>();
            Assert.That(battle.UsesPlanetaryResultLayout, Is.True);
            RawImage tab = battle
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == $"Result{category}ButtonImage");
            ContentEditorArtworkEditTarget target =
                tab.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.That(target.IsEditorSelected, Is.True);
            int updatedX = UILayout.GetSourceRect(tab.rectTransform).x + 8;
            ContentEditorFieldView x = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field =>
                    field.Field.Container.Name.LocalName == layoutMember
                    && field.Field.MemberName == nameof(SourceRectLayout.X)
                );

            x.GetComponentInChildren<TMP_InputField>(true)
                .onEndEdit.Invoke(updatedX.ToString(CultureInfo.InvariantCulture));

            Assert.That(UILayout.GetSourceRect(tab.rectTransform).x, Is.EqualTo(updatedX));
        }

        [Test]
        public void Render_FactionCombatResultsGallery_ShowsTheResultFrame()
        {
            const string resultFrame =
                "Pack/Factions/Alliance/Strategy/UI/Combat/tactical-result-frame";
            ConfigureInterfaceWindow(
                ContentEditorContentSections.CombatResultsCategory,
                new XElement(
                    nameof(StrategyWindowsTheme.BattleAlert),
                    new XElement(
                        nameof(BattleAlertWindowTheme.FrameImagePath),
                        "Pack/Factions/Alliance/Strategy/UI/Combat/tactical-begin-frame"
                    ),
                    new XElement(nameof(BattleAlertWindowTheme.ResultFrameImagePath), resultFrame)
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");

            SelectArtworkSurface(ContentEditorContentSections.CombatResultsCategory);

            RawImage frame = view.GetComponentInChildren<BattleAlertWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "FrameImage");
            Assert.That(frame.texture, Is.SameAs(assets.GetTexture(resultFrame)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateInterfaceThumbnail_FinderAfterMovingPersonnel_PreservesTheShipButton(
            bool customShip
        )
        {
            const string artwork = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            XElement finder = new(
                "Finder",
                new XElement(
                    "PersonnelButton",
                    new XElement("DownImagePath", artwork),
                    XElement.Parse(
                        "<SourceLayout><X>132</X><Y>108</Y><Width>49</Width><Height>30</Height></SourceLayout>"
                    )
                )
            );
            if (customShip)
                finder.Add(new XElement("ShipButton", new XElement("UpImagePath", artwork)));
            ConfigureInterfaceWindow(ContentEditorContentSections.FinderCategory, finder);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            var pages = navigation.Find("interfaces").Children;
            var fleets = pages.Single(node => node.Caption == "Finder window (fleets)");
            RawImage ShipSlot(Component root) =>
                root.GetComponentsInChildren<RawImage>(true)
                    .Single(image => image.name == "FourButtonLayoutShipButtonImage");
            RawImage Thumbnail() =>
                ShipSlot(view.CreateInterfaceThumbnail(fleets, canvas.transform, project, assets));

            RawImage original = Thumbnail();
            SelectPage(pages.Single(node => node.Caption == "Finder window (officers)"));
            RawImage personnel = ShipSlot(view.GetComponentInChildren<FinderWindowView>());
            Assert.That(UILayout.GetSourceRect(personnel.rectTransform).x, Is.EqualTo(132));

            RawImage after = Thumbnail();
            Assert.That(after.gameObject.activeSelf, Is.EqualTo(original.gameObject.activeSelf));
            if (original.gameObject.activeSelf)
                Assert.That(after.texture, Is.SameAs(original.texture));
            Assert.That(
                UILayout.GetSourceRect(after.rectTransform),
                Is.EqualTo(UILayout.GetSourceRect(original.rectTransform))
            );
        }

        [Test]
        public void CreateInterfaceThumbnail_EncyclopediaAfterThemeChange_RestoresTheTopicButton()
        {
            ContentEditorTreeNode Page(XElement button = null) =>
                ConfigureInterfaceWindow("Encyclopedia", new XElement("Encyclopedia", button));
            RawImage Topic(Component root) =>
                root.GetComponentsInChildren<RawImage>(true)
                    .Single(image => image.name == "LowerLayoutTopicButtonImage");
            RawImage Thumbnail() =>
                Topic(view.CreateInterfaceThumbnail(Page(), canvas.transform, project, assets));

            RawImage original = Thumbnail();
            const string artwork = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            SelectPage(Page(new XElement("TopicButton", new XElement("UpImagePath", artwork))));
            RawImage edited = Topic(view.GetComponentInChildren<EncyclopediaWindowView>());
            Assert.That(edited.texture, Is.SameAs(assets.GetTexture(artwork)));
            Assert.That(edited.texture, Is.Not.SameAs(original.texture));

            RawImage after = Thumbnail();
            Assert.That(after.gameObject.activeSelf, Is.EqualTo(original.gameObject.activeSelf));
            if (original.gameObject.activeSelf)
                Assert.That(after.texture, Is.SameAs(original.texture));
        }

        [Test]
        public void CreateInterfaceThumbnail_SharedBackgroundMoved_UsesTheUnsavedPosition()
        {
            var navigation = new ContentEditorNavigation();
            navigation.Render(project.GetCatalogs());
            var page = navigation.Find(ContentEditorContentSections.ConfirmationWindowPageKey);
            SelectPage(page);
            Canvas.ForceUpdateCanvases();
            const string id = "ConfirmationDialog/DialogSurface/BackgroundImage";
            var layer = view.GetComponentsInChildren<InterfaceLayerBinding>()
                .Single(binding => binding.ID == id);
            int x = layer.GetLayoutRect().x + 17;
            var handle = layer.GetComponent<ContentEditorArtworkEditTarget>();
            project.SetField(
                handle.Placements.Single().XField,
                x.ToString(CultureInfo.InvariantCulture)
            );
            var thumbnail = view.CreateInterfaceThumbnail(page, canvas.transform, project, assets);
            Canvas.ForceUpdateCanvases();
            var rendered = thumbnail
                .GetComponentsInChildren<InterfaceLayerBinding>()
                .Single(binding => binding.ID == id);
            Assert.That(rendered.GetLayoutRect().x, Is.EqualTo(x));
        }

        [Test]
        public void CreateInterfaceThumbnail_FactionMovesMissionCheckbox_UsesItsSavedPosition()
        {
            var page = ConfigureInterfaceWindow(
                ContentEditorContentSections.MissionCreateCategory,
                new XElement(
                    "MissionCreate",
                    new XElement(
                        "TitleImagePath",
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            const string id =
                "MissionCreateWindow/MissionSelection/MissionOddsCheckbox/CheckboxFrameImage";
            var theme = page.RelatedRecords.First(record =>
                !FactionThemes.IsNeutral(
                    record.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
                )
            );
            XElement layers = theme.Element.Element(nameof(FactionTheme.InterfaceLayers));
            if (layers == null)
                theme.Element.Add(layers = new XElement(nameof(FactionTheme.InterfaceLayers)));
            layers.Add(
                new XElement(
                    nameof(InterfaceLayer),
                    new XAttribute("ID", id),
                    new XElement("X", 21)
                )
            );
            RectTransform thumbnail = view.CreateInterfaceThumbnail(
                page,
                canvas.transform,
                project,
                assets
            );
            Canvas.ForceUpdateCanvases();
            InterfaceLayerBinding checkbox = thumbnail
                .GetComponentsInChildren<InterfaceLayerBinding>()
                .Single(binding => binding.ID == id);
            Assert.That(checkbox.GetLayoutRect().x, Is.EqualTo(21));
        }

        [Test]
        public void CreateInterfaceThumbnail_EncyclopediaTabMoved_PreservesItsEditedPosition()
        {
            const string tabPath = "IndexPanel/Tabs/AllDatabasesTabButtonImage";
            const string tabImage =
                "Pack/Shared/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-all-systems-button-pressed";
            Vector2Int offset = new(13, 7);
            ContentEditorTreeNode page = ConfigureInterfaceWindow(
                "Encyclopedia",
                new XElement(
                    nameof(StrategyWindowsTheme.Encyclopedia),
                    new XElement(
                        nameof(EncyclopediaWindowTheme.AllDatabasesButton),
                        new XElement(nameof(WindowButtonImageTheme.UpImagePath), tabImage),
                        new XElement(nameof(WindowButtonImageTheme.DownImagePath), tabImage),
                        new XElement(
                            nameof(WindowButtonImageTheme.SourceLayout),
                            new XElement(nameof(SourceRectLayout.X), offset.x),
                            new XElement(nameof(SourceRectLayout.Y), offset.y)
                        )
                    )
                )
            );
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                    .Single(surface => surface.name == "ArtworkWindowPreview");
            RectTransform tab = (RectTransform)
                preview.transform.Find("EncyclopediaWindow/" + tabPath);
            Vector2Int authored = UILayout.GetSourceRect(tab).position;
            SelectPage(page);
            Vector2Int edited = UILayout.GetSourceRect(tab).position;
            Assert.That(edited, Is.EqualTo(authored + offset));

            RectTransform thumbnail = view.CreateInterfaceThumbnail(
                page,
                canvas.transform,
                project,
                assets
            );

            RectTransform thumbnailTab = (RectTransform)thumbnail.Find(tabPath);
            Assert.That(UILayout.GetSourceRect(thumbnailTab).position, Is.EqualTo(edited));
        }

        [Test]
        public void Render_GalacticInformationDisplayFilterSelected_OpensItsSubmenu()
        {
            string address = ConfigureGalacticInformationDisplay();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.GalacticInformationDisplayCategory
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            int index = elements.options.FindIndex(option => option.text == "Popular support icon");
            Assert.That(index, Is.GreaterThanOrEqualTo(0));

            elements.value = index;

            GalacticInformationDisplayView display =
                view.GetComponentInChildren<GalacticInformationDisplayView>();
            GalacticInformationSubmenuView submenu =
                display.GetComponentInChildren<GalacticInformationSubmenuView>();
            Assert.That(
                submenu.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("Popular Support")
            );
            RawImage icon = submenu
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "PopularSupportFilterIconImage");
            Assert.That(icon.texture, Is.SameAs(assets.GetTexture(address)));
        }

        [Test]
        public void Render_GalacticInformationFilterMoved_PersistsItsOwnRowRelativePosition()
        {
            ConfigureGalacticInformationDisplay();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.GalacticInformationDisplayCategory
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            elements.value = elements.options.FindIndex(option =>
                option.text == "Popular support icon"
            );
            RawImage icon = view.GetComponentInChildren<GalacticInformationSubmenuView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "PopularSupportFilterIconImage");
            ContentEditorArtworkEditTarget target =
                icon.GetComponent<ContentEditorArtworkEditTarget>();
            RectInt origin = UILayout.GetSourceRect(icon.rectTransform);
            view.ArtworkPlacementSubmitted += changes =>
            {
                using (project.BeginEdit("Move filter icon"))
                    foreach (ContentEditorArtworkPlacementChange change in changes)
                        project.SetField(
                            change.Field,
                            change.Value.ToString(CultureInfo.InvariantCulture)
                        );
            };

            Assert.That(target.Nudge(new Vector2Int(4, 3)), Is.True);

            RenderForm();
            RawImage moved = view.GetComponentInChildren<GalacticInformationSubmenuView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "PopularSupportFilterIconImage");
            Assert.That(
                UILayout.GetSourceRect(moved.rectTransform).position,
                Is.EqualTo(origin.position + new Vector2Int(4, 3))
            );
        }

        [Test]
        public void Render_GalacticInformationBackgroundColor_PreservesAuthoredOpacity()
        {
            ConfigureGalacticInformationDisplay();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.GalacticInformationDisplayCategory
                    )
                )
            );
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");
            int colorIndex = elements.options.FindIndex(option =>
                option.text == "Background color"
            );
            Assert.That(colorIndex, Is.GreaterThanOrEqualTo(0));
            elements.value = colorIndex;
            ContentEditorColorPickerView picker =
                view.GetComponentInChildren<ContentEditorColorPickerView>();
            TMP_InputField hex = picker.GetComponentInChildren<TMP_InputField>();

            hex.text = "11223380";
            hex.onEndEdit.Invoke(hex.text);

            Assert.That(picker.Field.Value, Is.EqualTo("11223380"));
        }

        [Test]
        public void Render_ConstructionBackgroundChanged_UsesThePackArtwork()
        {
            const string address = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(
                    ContentEditorContentSections.GetInterfacePageKey(
                        ContentEditorContentSections.ConstructionCategory
                    )
                )
            );
            ContentEditorFieldView background =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field?.Caption == "Background");
            background.GetComponentInChildren<TMP_InputField>(true).onEndEdit.Invoke(address);

            ContentTextureBinding binding = view.GetComponentInChildren<ConstructionWindowView>()
                .GetComponentsInChildren<ContentTextureBinding>()
                .Single(item => item.WindowBackgroundID == "Construction");
            Assert.That(
                binding.GetComponent<RawImage>().texture,
                Is.SameAs(assets.GetTexture(address))
            );
            Assert.That(
                project.Definition.WindowBackgrounds.Single().ImagePath,
                Is.EqualTo(address)
            );
        }

        [TestCase("Header area", nameof(MessagesWindowLayout.HeaderArea))]
        [TestCase("Next button area", nameof(MessagesWindowLayout.NextButtonArea))]
        public void Render_DetailRegionSelectedFromMessageList_ShowsTheRegion(
            string caption,
            string member
        )
        {
            ConfigureMessageTheme("Alliance");
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );
            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            panels.value = panels.options.FindIndex(option => option.text == "Message list");
            MessagesWindowView messages = view.GetComponentInChildren<MessagesWindowView>();
            Assert.That(messages.IsRegionVisible(member), Is.False);
            TMP_Dropdown elements = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceElement");

            elements.value = elements.options.FindIndex(option => option.text == caption);

            Assert.That(messages.IsRegionVisible(member), Is.True);
        }

        [Test]
        public void Render_MissionResponsePanel_ShowsBothMissionResponseIcons()
        {
            ConfigureMessageTheme("Alliance");
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );

            TMP_Dropdown panels = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfacePanel");
            int missionResponse = panels.options.FindIndex(option =>
                option.text == "Mission response"
            );
            Assert.That(missionResponse, Is.GreaterThanOrEqualTo(0));

            panels.value = missionResponse;

            RawImage[] response = view.GetComponentInChildren<MessagesWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Where(image =>
                    image.name is "MissionContinueButton" or "MissionAbortButton"
                    && image.texture != null
                )
                .ToArray();
            Assert.That(response, Has.Length.EqualTo(2));
        }

        [Test]
        public void Render_InterfaceScope_ChangingAnImagePreservesTheOtherFactionAndCanBeUndone()
        {
            ConfigureMessageTheme("Alliance");
            ConfigureMessageTheme("Empire");
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentPackEditorRecord empire = navigation
                .Find("factions/Empire")
                .RelatedRecords.Single(record => record.Kind == nameof(FactionTheme));
            string before = empire.Element.ToString();
            SelectPage(
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey("Messages"))
            );
            TMP_Dropdown scope = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope");
            scope.value = scope.options.FindIndex(option => option.text == "Alliance");
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .First(control => control.Field.MemberName == "ImagePath");
            string original = field.Field.Value;
            string replacement = "Pack/Factions/Empire/Strategy/Messages/Images/advice";
            project.SetField(field.Field, replacement);
            Assert.That(field.Field.Value, Is.EqualTo(replacement));
            Assert.That(empire.Element.ToString(), Is.EqualTo(before));
            Assert.That(project.Undo(), Is.True);
            RenderForm();
            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .First(control => control.Field.MemberName == "ImagePath")
                    .Field.Value,
                Is.EqualTo(original)
            );
        }

        [TestCase("Alliance")]
        [TestCase("Empire")]
        public void Render_StartingMessages_ShowsResolvedFactionBackgroundInEveryRow(string faction)
        {
            ContentEditorTreeNode page = ConfigureMessageTheme(faction);
            string before = page.Record.Catalog.Document.Text;
            SelectPage(page);
            RenderSection("Messages");
            MessagesWindowTheme theme = ContentEditorPresentation
                .GetFactionTheme(
                    page.RelatedRecords.Single(record => record.Kind == nameof(FactionTheme))
                )
                .StrategyWindows.Messages;

            foreach (
                ContentEditorMessageRowView row in view.GetComponentsInChildren<ContentEditorMessageRowView>()
            )
            {
                string key = row.Message.Element("BackgroundImageKey")?.Value ?? "advice";
                RawImage thumbnail = row.GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "Thumbnail");
                Assert.That(
                    thumbnail.texture,
                    Is.SameAs(assets.GetTexture(theme.GetDetailImagePath(key)))
                );
                Assert.That(thumbnail.enabled, Is.True);
            }
            Assert.That(page.Record.Catalog.Document.Text, Is.EqualTo(before));
        }

        [TestCase(434)]
        [TestCase(800)]
        [TestCase(1200)]
        public void Render_StartingMessages_FitsBrowserAndEditorWithoutOverlapping(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 650);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Messages");
            Canvas.ForceUpdateCanvases();
            RectTransform browser = (RectTransform)view.transform.Find("MessageBrowser");
            ScrollAreaView editor = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            RectInt browserBounds = UILayout.GetSourceRect(browser);
            RectInt viewport = UILayout.GetSourceRect(editor.ScrollRoot);

            Assert.That(browserBounds.Overlaps(viewport), Is.False);
            Assert.That(browserBounds.xMax, Is.LessThanOrEqualTo(width));
            Assert.That(browserBounds.yMax, Is.LessThanOrEqualTo(650));
            Assert.That(viewport.xMax, Is.LessThanOrEqualTo(width));
            Assert.That(viewport.yMax, Is.LessThanOrEqualTo(650));
            ScrollAreaView list = browser.GetComponentInChildren<ScrollAreaView>();
            Assert.That(
                (
                    (RectTransform)
                        browser.GetComponentInChildren<ContentEditorMessageRowView>().transform
                )
                    .rect
                    .width,
                Is.EqualTo(Mathf.Floor(list.ViewportWidth))
            );
        }

        [Test]
        public void Render_StartingMessages_SearchPreservesTheSelectedBodyDraft()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Messages");
            ContentEditorFieldView body = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "Body");
            TMP_InputField input = body.GetComponentInChildren<TMP_InputField>();
            string original = body.Field.Value;
            input.text = "An unfinished message body";
            TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>()
                .Single(control => control.name == "MessageSearch");

            search.text = "Second advice";

            Assert.That(
                view.GetComponentsInChildren<ContentEditorMessageRowView>().Length,
                Is.EqualTo(1)
            );
            Assert.That(input.text, Is.EqualTo("An unfinished message body"));
            Assert.That(body.Field.Value, Is.EqualTo(original));
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void Render_StartingMessages_BackgroundSelectionRefreshesThumbnailAndCanBeUndone()
        {
            ContentEditorTreeNode page = ConfigureMessageTheme("Alliance");
            SelectPage(page);
            RenderSection("Messages");
            MessagesWindowTheme theme = ContentEditorPresentation
                .GetFactionTheme(
                    page.RelatedRecords.Single(record => record.Kind == nameof(FactionTheme))
                )
                .StrategyWindows.Messages;
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "BackgroundImageKey");
            TMP_Dropdown choices = field.GetComponentInChildren<TMP_Dropdown>();
            string original = field.Field.Value;
            int index = choices.options.FindIndex(option =>
                option.text == ContentPackEditorField.FormatName("ships arrived")
            );
            Assert.That(index, Is.GreaterThanOrEqualTo(0));

            choices.value = index;

            ContentEditorMessageRowView row =
                view.GetComponentsInChildren<ContentEditorMessageRowView>().First();
            Assert.That(
                row.Message.Element("BackgroundImageKey").Value,
                Is.EqualTo("ships_arrived")
            );
            Assert.That(
                row.GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "Thumbnail")
                    .texture,
                Is.SameAs(assets.GetTexture(theme.GetDetailImagePath("ships_arrived")))
            );
            Assert.That(project.Undo(), Is.True);
            RenderForm();
            Assert.That(
                view.GetComponentsInChildren<ContentEditorMessageRowView>()
                    .First()
                    .Message.Element("BackgroundImageKey")
                    ?.Value
                    ?? string.Empty,
                Is.EqualTo(original)
            );
        }

        [TestCase("")]
        [TestCase("not-configured")]
        public void Render_StartingMessages_BackgroundDefaultsAndMissingKeysRemainEditable(
            string key
        )
        {
            ContentEditorTreeNode page = ConfigureMessageTheme("Alliance");
            ContentPackEditorField title = page.Fields.First(field => field.MemberName == "Title");
            ContentPackEditorField background = ContentPackEditorField.CreateOptional(
                title.Record,
                title.XmlElement.Parent,
                "BackgroundImageKey",
                typeof(string)
            );
            project.SetField(background, key);
            string before = background.Record.Catalog.Document.Text;
            SelectPage(page);
            RenderSection("Messages");

            ContentEditorMessageRowView row =
                view.GetComponentsInChildren<ContentEditorMessageRowView>().First();
            RawImage thumbnail = row.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "Thumbnail");
            if (key.Length == 0)
            {
                MessagesWindowTheme theme = ContentEditorPresentation
                    .GetFactionTheme(
                        page.RelatedRecords.Single(record => record.Kind == nameof(FactionTheme))
                    )
                    .StrategyWindows.Messages;
                Assert.That(
                    thumbnail.texture,
                    Is.SameAs(assets.GetTexture(theme.GetDetailImagePath("advice")))
                );
            }
            else
            {
                Assert.That(thumbnail.enabled, Is.False);
                Assert.That(
                    row.GetComponentsInChildren<TMP_Text>().Any(text => text.text == "No image"),
                    Is.True
                );
                Assert.That(
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Single(control => control.Field.MemberName == "BackgroundImageKey")
                        .Field.Value,
                    Is.EqualTo(key)
                );
            }
            Assert.That(background.Record.Catalog.Document.Text, Is.EqualTo(before));
        }

        [Test]
        public void Render_StartingMessages_ExplicitDisplayImageOverridesTheThemeBackground()
        {
            ContentEditorTreeNode page = ConfigureMessageTheme("Alliance");
            ContentPackEditorField title = page.Fields.First(field => field.MemberName == "Title");
            MessagesWindowTheme theme = ContentEditorPresentation
                .GetFactionTheme(
                    page.RelatedRecords.Single(record => record.Kind == nameof(FactionTheme))
                )
                .StrategyWindows.Messages;
            string address = theme.GetDetailImagePath("ships_arrived");
            ContentPackEditorField image = ContentPackEditorField.CreateOptional(
                title.Record,
                title.XmlElement.Parent,
                "DisplayImagePath",
                typeof(string)
            );
            project.SetField(image, address);
            SelectPage(page);
            RenderSection("Messages");

            RawImage thumbnail = view.GetComponentsInChildren<ContentEditorMessageRowView>()
                .First()
                .GetComponentsInChildren<RawImage>()
                .Single(item => item.name == "Thumbnail");

            Assert.That(thumbnail.texture, Is.SameAs(assets.GetTexture(address)));
        }

        [Test]
        public void Render_StartingMessages_LeavingPageRestoresFullInspectorViewport()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Messages");

            RenderSection("Ship names");

            RectInt rect = UILayout.GetSourceRect(
                view.GetComponent<ScrollAreaLayout>().ScrollArea.ScrollRoot
            );
            Assert.That(rect.x, Is.Zero);
            Assert.That(rect.y, Is.Zero);
            Assert.That(view.GetComponentsInChildren<ContentEditorMessageRowView>(), Is.Empty);
        }

        [Test]
        public void Render_AddingProbabilityThreshold_LeavesXmlUntouchedUntilAValueIsEntered()
        {
            SelectSharedMissionRules();
            TMP_InputField score = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "NewScore");
            score.text = "1234";
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddScore")
                .onClick.Invoke();
            Assert.IsFalse(project.IsDirty);
            TMP_InputField cell = ProbabilityInput(1234, 0);

            cell.text = "42";
            cell.onEndEdit.Invoke(cell.text);

            Assert.IsTrue(project.IsDirty);
            Assert.AreEqual("42", cell.GetComponentInParent<ContentEditorFieldView>().Field.Value);
            Assert.IsTrue(project.Undo());
        }

        [Test]
        public void Render_AddingProbabilityThreshold_KeepsTheCurrentScrollOffset()
        {
            ((RectTransform)view.transform).SetSizeWithCurrentAnchors(
                RectTransform.Axis.Vertical,
                360
            );
            SelectSharedMissionRules();
            Canvas.ForceUpdateCanvases();
            ScrollAreaView scroll = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            scroll.RevealContentRect(48, scroll.ViewportHeight);
            float offset = scroll.ContentRoot.anchoredPosition.y;
            Assert.That(offset, Is.EqualTo(48).Within(0.1f));
            TMP_InputField score = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "NewScore");
            score.text = "1234";

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddScore")
                .onClick.Invoke();
            Canvas.ForceUpdateCanvases();

            Assert.That(ProbabilityInput(1234, 0).text, Is.Empty);
            Assert.That(scroll.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(0.1f));
        }

        [Test]
        public void Render_OfficerTraits_ShowsNamedSelectionsAndRetainsTheAuthoredSet()
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            string traitID = project.GetTraitOptions().Keys.First();
            project.SetFieldValues(officer.GetField("Traits"), new[] { traitID });
            RenderForm();
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.name == "TraitsField");
            Assert.IsFalse(
                field.GetComponentInChildren<TMP_InputField>(true).gameObject.activeSelf
            );
            UICheckboxView[] choices = field.GetComponentsInChildren<UICheckboxView>();
            Assert.AreEqual(project.GetTraitOptions().Count, choices.Length);
            Assert.AreEqual(1, choices.Count(choice => choice.IsChecked));
            CollectionAssert.AreEquivalent(
                project.GetTraitOptions().Values,
                choices.Select(choice => choice.GetComponentInChildren<TMP_Text>().text)
            );
        }

        [TestCase(680)]
        [TestCase(1100)]
        public void Render_OfficerTraitCheckbox_KeepsRanksTraitsAndScrollInPlace(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 520);
            var officer = project.AddUnit(project.GetCatalogs().First(c => c.Name == "Officers"));
            SelectRecord(officer);
            Canvas.ForceUpdateCanvases();
            var scroll = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            ContentEditorFieldView Field(string member) =>
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(row => row.Field?.MemberName == member);
            RectInt Bounds(string member) =>
                UILayout.GetSourceRect((RectTransform)Field(member).transform, scroll.ContentRoot);

            RectInt ranks = Bounds(nameof(Officer.AllowedRanks));
            RectInt traits = Bounds(nameof(Officer.Traits));
            Assert.That(ranks.yMax, Is.LessThanOrEqualTo(traits.yMin));
            scroll.AlignContentTop(traits.yMin - 110);
            float offset = scroll.ContentRoot.anchoredPosition.y;
            Assert.That(offset, Is.Positive);
            var choice = Field(nameof(Officer.Traits))
                .GetComponentsInChildren<UICheckboxView>()
                .First();
            UIComponentTestHelper.InvokeLifecycle(choice, "Awake");
            foreach (bool check in new[] { true, false })
            {
                choice.GetComponent<Toggle>().isOn = check;
                Assert.That(
                    officer.GetField(nameof(Officer.Traits)).Values.Any(),
                    Is.EqualTo(check)
                );
                view.Render(project, assets, officer, null, "General", rebind: false);
                Canvas.ForceUpdateCanvases();
                Assert.That(Bounds(nameof(Officer.AllowedRanks)), Is.EqualTo(ranks));
                Assert.That(Bounds(nameof(Officer.Traits)), Is.EqualTo(traits));
                Assert.That(scroll.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(0.1f));
            }
        }

        [Test]
        public void Render_RecruitingFactions_UsesNamedCheckboxesAndStoresTheSelectedID()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control =>
                    control
                        .GetComponentsInChildren<TMP_Text>(true)
                        .Any(label =>
                            label.name == "Label"
                            && label.text.StartsWith("Recruitable by", StringComparison.Ordinal)
                        )
                );
            var faction = project.GetFactionOptions().First();
            UICheckboxView choice = field
                .GetComponentsInChildren<UICheckboxView>()
                .Single(control =>
                    control.GetComponentInChildren<TMP_Text>().text == faction.Value
                );
            UIComponentTestHelper.InvokeLifecycle(choice, "Awake");
            choice.GetComponent<Toggle>().isOn = true;
            Assert.IsFalse(field.GetComponentsInChildren<TMP_InputField>().Any());
            Assert.IsTrue(
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Officers")
                    .Records.First()
                    .GetField("RecruitingFactionInstanceIDs")
                    .Values.Contains(faction.Key)
            );
        }

        [Test]
        public void Render_DirectoryPreview_OffersInheritedFilesWithoutEditingTheRoot()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Records.Any(record => record.Kind == "FactionTheme"));
            ContentPackEditorField field = catalog
                .Records.First()
                .GetFields()
                .Single(item => item.Name.Contains("advisor / Animation image root"));
            string original = field.Value;
            ContentEditorFieldView control = view.GetComponentsInChildren<ContentEditorFieldView>()
                .First();
            control.Render(
                ContentPackEditorProjector.BuildField(project, field),
                () => { },
                _ => { },
                (_, _, _) => { }
            );
            control.SetLayout(new Rect(0, 0, 340, 0), 0);
            Canvas.ForceUpdateCanvases();
            MenuDropdown selector = control.GetComponentInChildren<MenuDropdown>();
            Assert.IsNotNull(selector);
            Assert.Greater(selector.options.Count, 1);
            var preview = (RectTransform)control.transform.Find("Preview");
            var chooser = (RectTransform)selector.transform;
            Assert.That(
                preview.rect.yMin + preview.localPosition.y,
                Is.EqualTo(chooser.rect.yMin + chooser.localPosition.y).Within(1)
            );
            Assert.That(
                preview.rect.xMin + preview.localPosition.x,
                Is.GreaterThan(chooser.rect.xMax + chooser.localPosition.x)
            );
            selector.value = 1;
            Assert.AreEqual(original, field.Value);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_FieldGuidance_ShowsInfoIconsOnlyForDocumentedCaptions()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            int visible = 0;
            foreach (
                ContentEditorFieldView field in fields.Where(field =>
                    !string.IsNullOrWhiteSpace(field.Field.Value)
                )
            )
            {
                HelpTooltipView info = field
                    .GetComponentsInChildren<HelpTooltipView>(true)
                    .Single(help =>
                        help.transform.parent == field.transform && help.name == "Info"
                    );
                TMP_Text label = field
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Single(text =>
                        text.name == "Label" && text.transform.parent == field.transform
                    );
                bool expected =
                    label.gameObject.activeSelf && !string.IsNullOrWhiteSpace(field.Field.HelpText);
                Assert.AreEqual(expected, info.gameObject.activeSelf, field.Field.MemberName);
                Assert.IsNull(info.GetComponent<TMP_Text>());
                Assert.IsNotNull(
                    info.GetComponentsInChildren<Image>().Single(image => image.sprite != null)
                );
                Assert.IsNull(field.GetComponent<HelpTooltipView>());
                if (!expected)
                    continue;
                visible++;
                RectTransform root = (RectTransform)field.transform;
                Bounds icon = RectTransformUtility.CalculateRelativeRectTransformBounds(
                    root,
                    (RectTransform)info.transform
                );
                TMP_InputField value = field.GetComponentInChildren<TMP_InputField>();
                if (value != null)
                {
                    Bounds input = RectTransformUtility.CalculateRelativeRectTransformBounds(
                        root,
                        (RectTransform)value.transform
                    );
                    Assert.LessOrEqual(icon.max.x, input.min.x);
                }
            }
            Assert.Greater(visible, 0);
            view.transform.localScale = Vector3.one * 0.65f;
            Canvas.ForceUpdateCanvases();
            Image minimumZoomGlyph = view.GetComponentsInChildren<HelpTooltipView>()
                .First(info => info.gameObject.activeSelf)
                .GetComponentsInChildren<Image>()
                .Single(image => image.sprite != null);
            Vector3[] corners = new Vector3[4];
            minimumZoomGlyph.rectTransform.GetWorldCorners(corners);
            Assert.GreaterOrEqual(Vector3.Distance(corners[0], corners[3]), 15f);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_ChangingAnEnum_UsesTheSharedSelectorAndUpdatesTheDocument()
        {
            var candidate = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog => catalog.Records)
                .Select(record => new
                {
                    Record = record,
                    Field = record
                        .GetFields()
                        .FirstOrDefault(field =>
                            !field.IsList
                            && !field.IsMedia
                            && field.Choices.Count > 1
                            && field.Choices.Contains(field.Value)
                        ),
                })
                .First(item => item.Field != null);
            SelectRecord(candidate.Record);
            ContentEditorFieldView fieldView =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .First(field =>
                        field
                            .GetComponentsInChildren<TMP_Text>()
                            .Any(label =>
                                label.name == "Label" && label.text == candidate.Field.Caption
                            )
                    );
            TMP_Dropdown selector = fieldView.GetComponentInChildren<MenuDropdown>();
            Assert.IsNotNull(selector);
            string next = candidate.Field.Choices.First(choice => choice != candidate.Field.Value);
            selector.value = Array.IndexOf(candidate.Field.Choices.ToArray(), next);
            Assert.AreEqual(next, candidate.Field.Value);
            Assert.IsTrue(project.IsDirty);
        }

        [Test]
        public void Render_BooleanField_AlignsCheckboxWithCaption()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentEditorFieldView boolean = view.GetComponentsInChildren<ContentEditorFieldView>()
                .First(field =>
                    field.Field.IsBoolean && field.GetComponentInChildren<UICheckboxView>() != null
                );
            RectTransform label = boolean
                .GetComponentsInChildren<TMP_Text>()
                .Single(item => item.name == "Label")
                .rectTransform;
            RectTransform frame = boolean
                .GetComponentsInChildren<RawImage>()
                .Single(item => item.name == "Frame")
                .rectTransform;
            Assert.That(
                frame.TransformPoint(frame.rect.max).x,
                Is.LessThan(label.TransformPoint(label.rect.min).x)
            );
            Assert.That(
                frame.TransformPoint(frame.rect.center).y,
                Is.EqualTo(label.TransformPoint(label.rect.center).y).Within(0.5)
            );
        }

        [Test]
        public void Render_TraitsAndSharedRules_GroupsControlsByTheirActualScope()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            string[] roots = navigation
                .GetRows(string.Empty)
                .Where(node => node.Depth == 0)
                .Select(node => node.Caption)
                .ToArray();
            Assert.Less(
                Array.IndexOf(roots, "Officer traits"),
                Array.IndexOf(roots, "Starting setup")
            );
            Assert.AreEqual("Officer traits", roots[Array.IndexOf(roots, "Units") + 1]);
            Assert.AreEqual("Starting setup", roots[roots.Length - 2]);
            navigation.SetExpanded(true);
            ContentEditorTreeNode[] pages = navigation.GetRows(string.Empty).ToArray();
            ContentEditorTreeNode difficulty = pages.Single(node => node.Caption == "Difficulty");
            Assert.IsTrue(
                difficulty.Fields.Any(field => field.MemberName == "MissionSuccessChancePoints")
            );
            Assert.IsTrue(
                difficulty.Fields.Any(field => field.MemberName == "ResearchSpeedPercent")
            );
            Assert.IsFalse(
                pages
                    .Where(node => node.MissionID != null)
                    .SelectMany(node => node.Fields)
                    .Any(field => field.Group == "DifficultyModifiers")
            );
            Assert.IsNotNull(
                navigation
                    .GetRows("Mission success chance points")
                    .SingleOrDefault(node => node.Key == difficulty.Key)
            );
        }

        [TestCase(900)]
        [TestCase(1600)]
        public void Render_NestedGeneration_ShowsSeparateSectionsAndCompleteFieldCaptions(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "GameGenerationConfig");

            SelectRecord(theme);
            RenderSection("Galaxy");
            RenderSection("Galaxy");
            Canvas.ForceUpdateCanvases();

            string[] headings = view.GetComponentsInChildren<TMP_Text>()
                .Where(label => label.name.StartsWith("GroupTemplate", StringComparison.Ordinal))
                .Select(label => label.text)
                .ToArray();
            Assert.IsNotEmpty(view.GetComponentsInChildren<CollectionEditorView>());
            Assert.IsFalse(headings.Any(heading => heading.Contains(" / ")));
            foreach (
                ContentEditorFieldView control in view.GetComponentsInChildren<ContentEditorFieldView>()
            )
            {
                TMP_Text label = control
                    .GetComponentsInChildren<TMP_Text>()
                    .SingleOrDefault(text =>
                        text.name == "Label" && text.transform.parent == control.transform
                    );
                if (label == null)
                {
                    Assert.IsTrue(control.Field.IsNumber);
                    Assert.IsNotNull(control.GetComponentInChildren<TMP_InputField>());
                    continue;
                }
                Assert.IsFalse(label.text.Contains(" / "), label.text);
                Assert.LessOrEqual(
                    label
                        .GetPreferredValues(
                            label.text,
                            label.rectTransform.rect.width,
                            float.PositiveInfinity
                        )
                        .y,
                    label.rectTransform.rect.height + 0.1f,
                    label.text
                );
            }
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_StartingSetupRange_ShowsDescriptionIconBesideGroupedCaption()
        {
            ContentPackEditorRecord setup = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "GameGenerationConfig");

            SelectRecord(setup);
            RenderSection("Resources");
            Canvas.ForceUpdateCanvases();

            TMP_Text caption = view.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.text == "Core energy");
            HelpTooltipView info = caption.GetComponentInChildren<HelpTooltipView>();
            Assert.IsNotNull(info);
            Assert.IsTrue(info.gameObject.activeSelf);
            TMP_LineInfo line = caption.textInfo.lineInfo[0];
            float lineCenter = -(line.ascender + line.descender) * 0.5f;
            Assert.AreEqual(
                lineCenter,
                UILayout.GetSourceRect((RectTransform)info.transform).center.y,
                1f
            );
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_InvalidAuthoredBoolean_AllowsRepairThroughTheTextInput()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            XDocument xml = XDocument.Parse(catalog.Document.Text);
            xml.Root.Elements().First().SetElementValue("CanBetray", "not-a-bool");
            project.SetDocumentText(catalog.Document, xml.ToString());

            Assert.DoesNotThrow(() => RenderForm());
            SelectRecord(
                project.GetCatalogs().First(item => item.Name == "Officers").Records.First()
            );
            TMP_InputField input = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "CanbetrayField")
                .GetComponentInChildren<TMP_InputField>();
            Assert.AreEqual("not-a-bool", input.text);
            input.SetTextWithoutNotify("true");
            input.onEndEdit.Invoke("true");

            Assert.IsTrue(view.Commit());
            StringAssert.Contains("<CanBetray>true</CanBetray>", catalog.Document.Text);
        }

        [Test]
        public void Render_InvalidArtworkAddress_KeepsTheCompactChooserAvailable()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            XDocument xml = XDocument.Parse(catalog.Document.Text);
            xml.Root.Elements()
                .First()
                .SetElementValue("EncyclopediaImagePath", "unscoped/image.png");
            project.SetDocumentText(catalog.Document, xml.ToString());

            Assert.DoesNotThrow(() => RenderForm());
            SelectRecord(
                project.GetCatalogs().First(item => item.Name == "Officers").Records.First()
            );
            RenderSection("Encyclopedia");
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "EncyclopediaimagepathField");
            TMP_InputField input = field.GetComponentInChildren<TMP_InputField>(true);
            TMP_Text selected = field
                .GetComponentsInChildren<TMP_Text>(true)
                .Single(text => text.name == "SelectedMedia");

            Assert.IsFalse(input.gameObject.activeSelf);
            Assert.AreEqual("image.png", selected.text);
            Assert.IsFalse(selected.gameObject.activeSelf);
            Assert.IsTrue(
                field.GetComponentsInChildren<Button>().Any(button => button.name == "Import")
            );
        }

        [Test]
        public void Render_InvalidEnum_OffersTheTypedSelectorAndKeepsTheDraftUnchanged()
        {
            ContentPackEditorRecord building = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Buildings")
                .Records.First();
            XDocument xml = XDocument.Parse(building.Catalog.Document.Text);
            xml.Root.Elements().First().SetElementValue("BuildingType", "InvalidKind");
            project.SetDocumentText(building.Catalog.Document, xml.ToString());
            RenderForm();
            building = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Buildings")
                .Records.First();
            SelectRecord(building);
            ContentEditorFieldView row = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "BuildingType");
            TMP_Dropdown selector = row.GetComponentInChildren<TMP_Dropdown>();
            Assert.IsNotNull(selector);
            Assert.Greater(selector.options.Count, 1);
            row.ValidateCurrent();
            Assert.IsTrue(row.HasError);
            Assert.AreEqual("InvalidKind", building.GetField("BuildingType").Value);
        }

        [TestCase("Faction", 2088)]
        [TestCase("Officer", 1650)]
        [TestCase("CapitalShip", 2088)]
        [TestCase("Starfighter", 1650)]
        public void Render_GeneralSections_KeepFieldsInsideBothColumnsWhenResized(
            string kind,
            int width
        )
        {
            if (kind == "Faction")
            {
                ContentEditorNavigation navigation = new();
                navigation.Render(project.GetCatalogs());
                SelectPage(navigation.Find("factions/Alliance"));
            }
            else
                SelectRecord(
                    project
                        .GetCatalogs()
                        .SelectMany(catalog => catalog.Records)
                        .First(record => record.Kind == kind)
                );

            ScrollAreaView scroll = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            foreach (int size in new[] { width, 800, width })
            {
                ((RectTransform)view.transform).sizeDelta = new Vector2(size, 900);
                Canvas.ForceUpdateCanvases();
                RenderSection("General");
                Canvas.ForceUpdateCanvases();
                RectInt[] panels = scroll
                    .ContentRoot.GetComponentsInChildren<ContentEditorCardView>()
                    .Where(card => card.transform.parent == scroll.ContentRoot)
                    .Select(card => UILayout.GetSourceRect(card.RectTransform))
                    .ToArray();
                Assert.That(
                    panels.Select(panel => panel.x).Distinct().Count(),
                    Is.EqualTo(size == width ? 2 : 1)
                );
                Assert.That(
                    panels.Max(panel => panel.xMax),
                    Is.EqualTo(scroll.ViewportWidth).Within(1)
                );
                for (int i = 0; i < panels.Length; i++)
                for (int j = i + 1; j < panels.Length; j++)
                    Assert.That(panels[i].Overlaps(panels[j]), Is.False);

                var rows = scroll.ContentRoot.GetComponentsInChildren<ContentEditorFieldView>();
                Assert.That(rows, Is.Not.Empty);
                if (kind == "Officer")
                {
                    RectTransform Value(string member, string control) =>
                        (RectTransform)
                            rows.Single(row => row.Field.MemberName == member)
                                .transform.Find(control);
                    Assert.That(
                        Value("OwnerInstanceID", "Choice").offsetMin.x,
                        Is.EqualTo(Value("InstanceID", "Value").offsetMin.x)
                    );
                }
                foreach (var row in rows)
                {
                    var card = row.transform.parent.GetComponent<ContentEditorCardView>();
                    Assert.That(card, Is.Not.Null, row.name);
                    Assert.That(card.transform.parent, Is.SameAs(scroll.ContentRoot));
                    AssertPaddedChild(card, (RectTransform)row.transform);
                }
            }
        }

        [TestCase("Faction")]
        [TestCase("CapitalShip")]
        [TestCase("Mission artwork")]
        [TestCase("Mission rules")]
        public void Render_WideMainPage_FillsTheInspectorViewport(string page)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(1400, 900);
            Canvas.ForceUpdateCanvases();
            if (page != "CapitalShip")
            {
                ContentEditorNavigation navigation = new();
                navigation.Render(project.GetCatalogs());
                SelectPage(
                    navigation.Find(page == "Faction" ? "factions/Alliance" : "missions/Diplomacy")
                );
                if (page.StartsWith("Mission", StringComparison.Ordinal))
                    RenderSection(page == "Mission artwork" ? "General" : "Rules");
            }
            else
                SelectRecord(
                    project
                        .GetCatalogs()
                        .SelectMany(catalog => catalog.Records)
                        .First(record => record.Kind == "CapitalShip")
                );

            ScrollAreaView scroll = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            RectInt[] panels = scroll
                .ContentRoot.GetComponentsInChildren<ContentEditorCardView>()
                .Where(card => card.transform.parent == scroll.ContentRoot)
                .Select(card => UILayout.GetSourceRect(card.RectTransform))
                .Where(rect => page != "Mission rules" || rect.x == 0)
                .OrderBy(rect => rect.y)
                .ToArray();
            Assert.That(panels, Is.Not.Empty);
            Assert.That(panels.All(panel => panel.xMin == 0), Is.True);
            Assert.That(panels[0].y, Is.Zero);
            for (int index = 1; index < panels.Length; index++)
                Assert.That(panels[index].y - panels[index - 1].yMax, Is.EqualTo(12));
            Assert.That(
                panels.All(panel => panel.xMax == Mathf.FloorToInt(scroll.ViewportWidth)),
                Is.True
            );
        }

        [TestCase(420)]
        [TestCase(1000)]
        public void Render_RulesAndMissionPages_KeepsWrappedTextAndControlsInsideTheirRows(
            int width
        )
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            navigation.SetExpanded(true);
            ContentEditorTreeNode[] pages = navigation
                .GetRows(string.Empty)
                .Where(node => node.Record != null || node.Fields != null)
                .Where(node => node.Record?.Kind != "GameEvent")
                .GroupBy(node =>
                    (
                        Kind: node.Record?.Kind,
                        Group: node.Fields?.FirstOrDefault()?.Group,
                        Mission: node.MissionID != null
                    )
                )
                .Select(group =>
                    group
                        .OrderByDescending(node =>
                            node.Fields?.Count ?? node.Record.GetFields().Count
                        )
                        .First()
                )
                .ToArray();
            foreach (ContentEditorTreeNode page in pages)
            {
                SelectPage(page);
                if (page.Record?.Kind == "GameGenerationConfig")
                    RenderSection(ContentEditorContentSections.GenerationSections[0]);
                if (
                    page.MissionID != null
                    && page.Fields.Any(field => field.Record.Kind == "GameConfig")
                )
                    RenderSection("Rules");
                Canvas.ForceUpdateCanvases();
                Assert.IsTrue(view.Commit(), page.Key);
                Assert.IsFalse(project.IsDirty, page.Key);
                foreach (
                    ContentEditorFieldView control in view.GetComponentsInChildren<ContentEditorFieldView>()
                )
                {
                    RectTransform rect = (RectTransform)control.transform;
                    foreach (
                        TMP_InputField input in control.GetComponentsInChildren<TMP_InputField>()
                    )
                    {
                        Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                            rect,
                            input.transform
                        );
                        Assert.LessOrEqual(
                            bounds.max.x,
                            rect.rect.xMax + 1,
                            page.Caption + "/" + control.name
                        );
                        Assert.GreaterOrEqual(
                            bounds.min.x,
                            rect.rect.xMin - 1,
                            page.Caption + "/" + control.name
                        );
                        Assert.GreaterOrEqual(
                            bounds.min.y,
                            rect.rect.yMin - 1,
                            page.Caption + "/" + control.name
                        );
                    }
                }
                foreach (
                    TMP_Text label in view.GetComponentsInChildren<TMP_Text>()
                        .Where(text =>
                            text.name.StartsWith("GroupTemplate", StringComparison.Ordinal)
                            || text.name == "Label"
                                && text.transform.parent.GetComponent<ContentEditorFieldView>()
                                    != null
                        )
                )
                {
                    if (label.text is "Score" or "Threshold")
                    {
                        label.ForceMeshUpdate();
                        Assert.AreEqual(
                            1,
                            label.textInfo.lineCount,
                            page.Caption + ": " + label.text
                        );
                    }
                    Assert.LessOrEqual(
                        label
                            .GetPreferredValues(
                                label.text,
                                label.rectTransform.rect.width,
                                float.PositiveInfinity
                            )
                            .y,
                        label.rectTransform.rect.height + 1,
                        page.Caption + ": " + label.text
                    );
                }
            }
            Assert.IsFalse(project.IsDirty);
            Assert.AreEqual(
                1,
                Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count()
            );
        }

        [Test]
        public void Render_StackedInput_OutlinesRemainInsideTheFieldAndScrollMask()
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            SelectRecord(officer);
            RenderSection("Encyclopedia");
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.name == "EncyclopediadescriptionField");
            field.SetLayout(new Rect(0, 0, 340, field.Height), 0);
            Canvas.ForceUpdateCanvases();
            TMP_InputField input = field.GetComponentInChildren<TMP_InputField>();
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                field.transform,
                input.transform
            );
            float border = Mathf.Abs(input.GetComponent<Outline>().effectDistance.x);
            Assert.GreaterOrEqual(
                bounds.min.x - border,
                ((RectTransform)field.transform).rect.xMin
            );
        }

        [Test]
        public void Render_NarrowMapProperties_GivesNamesTheFullPropertyColumn()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(340, 900);
            Canvas.ForceUpdateCanvases();
            SelectRecord(project.GetCatalogs().First(catalog => catalog.IsMap).Records.First());
            Canvas.ForceUpdateCanvases();
            ContentEditorFieldView name = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "DisplayName");
            TMP_InputField input = name.GetComponentInChildren<TMP_InputField>();

            Assert.GreaterOrEqual(
                ((RectTransform)input.transform).rect.width,
                ((RectTransform)name.transform).rect.width - 16
            );
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        [TestCase("Building")]
        public void Render_UnitArtwork_ShowsEverySupportedImageField(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind);
            SelectRecord(unit);
            RenderSection("Artwork");

            HashSet<string> members = new(StringComparer.Ordinal);
            Button[] sizes = view.GetComponentsInChildren<Button>()
                .Where(button =>
                    button.name.StartsWith("UnitArtworkSize", StringComparison.Ordinal)
                )
                .ToArray();
            int count = Math.Max(1, sizes.Length);
            for (int index = 0; index < count; index++)
            {
                if (sizes.Length > 0)
                    sizes[index].onClick.Invoke();
                ContentEditorFieldView[] fields =
                    view.GetComponentsInChildren<ContentEditorFieldView>();
                Assert.IsTrue(fields.All(field => field.Field.Record.Element == unit.Element));
                members.UnionWith(fields.Select(field => field.Field.MemberName));
            }
            CollectionAssert.IsSubsetOf(ContentEditorUnitArtworkLayout.GetMembers(unit), members);
        }

        [Test]
        public void Render_UnitArtworkFile_UsesSingleImageActionWithoutRedundantControls()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SelectRecord(unit);
            RenderSection("Artwork");
            ContentEditorFieldView image = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "DisplayImagePath");
            TMP_InputField input = image.GetComponentInChildren<TMP_InputField>(true);
            TMP_Text selected = image
                .GetComponentsInChildren<TMP_Text>(true)
                .Single(text => text.name == "SelectedMedia");

            Assert.IsFalse(input.gameObject.activeSelf);
            Assert.IsFalse(selected.gameObject.activeSelf);
            Button action = image.GetComponentsInChildren<Button>().Single();
            Assert.AreEqual("Import", action.name);
            Assert.AreEqual("Change image...", action.GetComponentInChildren<TMP_Text>().text);
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        [TestCase("Building")]
        public void Render_UnitArtworkCards_KeepEveryDirectChildInsideTheContentInset(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == kind
                    && (
                        kind != "Building"
                        || !ContentEditorUnitArtworkLayout.IsHeadquartersIcon(record)
                    )
                );
            SelectRecord(unit);
            RenderSection("Artwork");
            Canvas.ForceUpdateCanvases();

            ContentEditorCardView[] cards = view.GetComponentsInChildren<ContentEditorCardView>();

            Assert.IsNotEmpty(cards);
            foreach (ContentEditorCardView card in cards)
            {
                Assert.Greater(card.transform.childCount, 0, card.name);
                foreach (
                    RectTransform child in card.GetComponentsInChildren<RectTransform>()
                        .Where(rect => rect.parent == card.transform && rect.gameObject.activeSelf)
                )
                    AssertPaddedChild(card, child);
            }
        }

        /// <summary>
        /// Checks the child's actual local edges against its owning card's content area.
        /// </summary>
        /// <param name="card">The visible inspector panel.</param>
        /// <param name="child">A direct child of that panel.</param>
        private static void AssertPaddedChild(ContentEditorCardView card, RectTransform child)
        {
            float right = card.RectTransform.rect.width - ContentEditorCardView.ContentInset;
            float bottom = card.RectTransform.rect.height - ContentEditorCardView.ContentInset;
            RectInt bounds = UILayout.GetSourceRect(child);
            Assert.GreaterOrEqual(
                bounds.xMin,
                ContentEditorCardView.ContentInset,
                card.name + "/" + child.name
            );
            Assert.LessOrEqual(bounds.xMax, right + 1, card.name + "/" + child.name);
            Assert.GreaterOrEqual(
                bounds.yMin,
                ContentEditorCardView.ContentInset,
                card.name + "/" + child.name
            );
            Assert.LessOrEqual(bounds.yMax, bottom + 1, card.name + "/" + child.name);
        }

        [Test]
        public void Render_AfterUnitArtwork_HidesEveryArtworkCardFromOtherSections()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer");
            SelectRecord(unit);
            RenderSection("Artwork");
            string[] artworkCards = view.GetComponentsInChildren<ContentEditorCardView>()
                .Select(card => card.name)
                .ToArray();
            Assert.IsNotEmpty(artworkCards);

            RenderSection("General");

            var cards = view.GetComponentsInChildren<ContentEditorCardView>();
            Assert.IsNotEmpty(cards);
            Assert.IsEmpty(cards.Select(card => card.name).Intersect(artworkCards));
        }

        [Test]
        public void Render_UnitArtworkImages_ShowsOneSemanticCardPerField()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SelectRecord(unit);
            RenderSection("Artwork");

            ContentEditorCardView results = view.GetComponentsInChildren<ContentEditorCardView>()
                .Single(card => card.name.EndsWith("-Images", StringComparison.Ordinal));
            ContentEditorFieldView[] fields =
                results.GetComponentsInChildren<ContentEditorFieldView>();
            RawImage[] previews = results
                .GetComponentsInChildren<RawImage>()
                .Where(image => image.name.Contains("Output-", StringComparison.Ordinal))
                .ToArray();

            Assert.IsNotEmpty(fields);
            Assert.IsNotEmpty(previews);
            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorCardView>()
                    .Any(card => card.name.Contains("OutputFiles", StringComparison.Ordinal))
            );
            foreach (
                RawImage backing in previews.Where(image =>
                    image.name.EndsWith("-Backing", StringComparison.Ordinal)
                )
            )
            {
                ContentEditorFieldView field = fields.Single(candidate =>
                    backing.name.EndsWith(
                        "Output-" + candidate.Field.MemberName + "-Backing",
                        StringComparison.Ordinal
                    )
                );
                RectInt imageBounds = UILayout.GetSourceRect(backing.rectTransform);
                RectInt fieldBounds = UILayout.GetSourceRect((RectTransform)field.transform);
                Assert.AreEqual(imageBounds.x, fieldBounds.x, field.name);
                Assert.AreEqual(imageBounds.width, fieldBounds.width, field.name);
                Assert.GreaterOrEqual(fieldBounds.y, imageBounds.yMax, field.name);
                Button[] actions = field.GetComponentsInChildren<Button>();
                Assert.AreEqual(1, actions.Length, field.name);
                StringAssert.Contains(
                    "image...",
                    actions[0].GetComponentInChildren<TMP_Text>().text
                );
            }
            Assert.IsTrue(
                results
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Gameplay images")
            );
            Assert.IsFalse(
                results
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text is "display" or "encyclopedia")
            );
        }

        [TestCase("Starfighter")]
        [TestCase("Officer")]
        public void Render_UnitArtwork_PutsLargeImagesInIllustrations(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");

            ContentEditorCardView illustrations =
                view.GetComponentsInChildren<ContentEditorCardView>()
                    .Single(card => card.name.EndsWith("-Illustrations", StringComparison.Ordinal));
            CollectionAssert.AreEquivalent(
                new[] { "MessageImagePath", "EncyclopediaImagePath" },
                illustrations
                    .GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(field => field.Field.MemberName)
            );
        }

        [TestCase("EncyclopediaImagePath", "MessageImagePath")]
        [TestCase("MessageImagePath", "EncyclopediaImagePath")]
        public void Render_UseOtherIllustration_AssignsTheSameAssetAddress(
            string source,
            string target
        )
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            string address = unit.GetField("EncyclopediaImagePath").Value;
            project.SetField(unit.GetField(target), string.Empty);
            project.SetField(unit.GetField(source), address);
            SelectRecord(unit);
            RenderSection("Artwork");

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ReuseIllustration-" + target)
                .onClick.Invoke();

            Assert.AreEqual(address, unit.GetField(target).Value);
        }

        [Test]
        public void Render_UnitArtworkWithLargeImage_OffersGenerationForOrdinaryOutputs()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer" && record.Catalog.Faction == "Alliance");
            ContentPackEditorField requestedSource = null;
            IReadOnlyList<ContentPackEditorField> requestedTargets = null;
            view.ArtworkCutsRequested += (source, targets) =>
            {
                requestedSource = source;
                requestedTargets = targets;
            };
            SelectRecord(unit);
            RenderSection("Artwork");

            Button action = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "GenerateArtworkCuts");
            action.onClick.Invoke();

            Assert.AreEqual(
                "Generate cuts from message image",
                action.GetComponentInChildren<TMP_Text>().text
            );
            Assert.AreEqual("MessageImagePath", requestedSource.MemberName);
            CollectionAssert.AreEquivalent(
                new[] { "DisplayImagePath", "SmallDisplayImagePath", "EncyclopediaImagePath" },
                requestedTargets.Select(field => field.MemberName).ToArray()
            );
        }

        [TestCase("CapitalShip", false)]
        [TestCase("Starfighter", false)]
        [TestCase("Starfighter", true)]
        public void Render_ShipArtwork_OffersGameplayAndEncyclopediaCuts(
            string kind,
            bool useLargeDisplay
        )
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            if (useLargeDisplay)
                project.SetField(
                    unit.GetField("DisplayImagePath"),
                    unit.GetField("EncyclopediaImagePath").Value
                );
            ContentPackEditorField requestedSource = null;
            IReadOnlyList<ContentPackEditorField> requestedTargets = null;
            view.ArtworkCutsRequested += (source, targets) =>
            {
                requestedSource = source;
                requestedTargets = targets;
            };
            SelectRecord(unit);
            RenderSection("Artwork");

            Button action = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "GenerateArtworkCuts");
            action.onClick.Invoke();

            Assert.AreEqual(
                "Generate cuts from display image",
                action.GetComponentInChildren<TMP_Text>().text
            );
            Assert.AreEqual("DisplayImagePath", requestedSource.MemberName);
            CollectionAssert.AreEquivalent(
                new[] { "SmallDisplayImagePath", "BattleResultImagePath", "EncyclopediaImagePath" },
                requestedTargets.Select(field => field.MemberName).ToArray()
            );
        }

        [TestCase("CapitalShip", "MessageImagePath")]
        [TestCase("Starfighter", "EncyclopediaImagePath")]
        public void Render_ShipWithOnlyAnIllustration_OffersCutsForOtherSupportedSlots(
            string kind,
            string sourceMember
        )
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            string address = unit.GetField("EncyclopediaImagePath").Value;
            foreach (
                string member in new[]
                {
                    "MessageImagePath",
                    "EncyclopediaImagePath",
                    "DisplayImagePath",
                    "SmallDisplayImagePath",
                    "BattleResultImagePath",
                }
            )
                project.SetField(
                    unit.GetField(member),
                    member == sourceMember ? address : string.Empty
                );
            ContentPackEditorField requestedSource = null;
            IReadOnlyList<ContentPackEditorField> requestedTargets = null;
            view.ArtworkCutsRequested += (source, targets) =>
            {
                requestedSource = source;
                requestedTargets = targets;
            };
            SelectRecord(unit);
            RenderSection("Artwork");

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "GenerateArtworkCuts")
                .onClick.Invoke();

            Assert.AreEqual(sourceMember, requestedSource.MemberName);
            var expected = new[]
            {
                "DisplayImagePath",
                "SmallDisplayImagePath",
                "BattleResultImagePath",
            };
            CollectionAssert.AreEquivalent(
                sourceMember == "MessageImagePath"
                    ? expected.Append("EncyclopediaImagePath")
                    : expected,
                requestedTargets.Select(field => field.MemberName)
            );
        }

        [Test]
        public void Render_StarfighterArtworkWithUndersizedDisplay_OffersOnlySmallCut()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            project.SetField(
                unit.GetField("DisplayImagePath"),
                unit.GetField("SmallDisplayImagePath").Value
            );
            ContentPackEditorField requestedSource = null;
            IReadOnlyList<ContentPackEditorField> requestedTargets = null;
            view.ArtworkCutsRequested += (source, targets) =>
            {
                requestedSource = source;
                requestedTargets = targets;
            };
            SelectRecord(unit);
            RenderSection("Artwork");

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "GenerateArtworkCuts")
                .onClick.Invoke();

            Assert.AreEqual("DisplayImagePath", requestedSource.MemberName);
            Assert.AreEqual("SmallDisplayImagePath", requestedTargets.Single().MemberName);
        }

        [TestCase("SpecialForce")]
        [TestCase("Building")]
        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_NonOfficerArtworkWithMessage_UsesDisplayAsGenerationSource(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == kind
                    && (
                        kind != "Building"
                        || !ContentEditorUnitArtworkLayout.IsHeadquartersIcon(record)
                    )
                );
            ContentPackEditorField display = unit.GetField("DisplayImagePath");
            ContentPackEditorField message = unit.GetField("MessageImagePath");
            if (string.IsNullOrWhiteSpace(message.Value))
                project.SetField(message, display.Value);
            ContentPackEditorField requestedSource = null;
            view.ArtworkCutsRequested += (source, _) => requestedSource = source;
            SelectRecord(unit);
            RenderSection("Artwork");

            Button action = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "GenerateArtworkCuts");
            action.onClick.Invoke();

            Assert.AreEqual(
                "Generate cuts from display image",
                action.GetComponentInChildren<TMP_Text>().text
            );
            Assert.AreEqual("DisplayImagePath", requestedSource.MemberName);
            Assert.AreSame(display.XmlElement, requestedSource.XmlElement);
        }

        [Test]
        public void Render_UnitArtworkImages_FramesCurrentOutputsWithEffectiveBackground()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            FactionTheme gameplayTheme = SetGameplayWindowBackgrounds();
            string backgroundAddress = gameplayTheme
                .StrategyWindows
                .Fleet
                .DetailBackgroundImagePath;
            SelectRecord(unit);
            RenderSection("Artwork");

            RawImage backing = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "Output-SmallDisplayImagePath-Backing",
                        StringComparison.Ordinal
                    )
                );
            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "Output-SmallDisplayImagePath-Background",
                        StringComparison.Ordinal
                    )
                );

            Assert.AreSame(assets.GetTexture(backgroundAddress), background.texture);
            Assert.AreEqual(
                UILayout.GetSourceRect(backing.rectTransform),
                UILayout.GetSourceRect(background.rectTransform)
            );
        }

        [TestCase("CapitalShip", "CapitalShipBackgroundImagePath")]
        [TestCase("Starfighter", "StarfighterBackgroundImagePath")]
        public void Render_ShipArtworkBackgroundOverride_UsesUnitBackgroundForEncyclopedia(
            string kind,
            string defaultMember
        )
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            SetFactionArtworkBackground(
                defaultMember,
                unit.GetField("EncyclopediaImagePath").Value
            );
            string address = unit.GetField("DisplayImagePath").Value;
            project.SetField(unit.GetField("BackgroundImagePath"), address);
            SelectRecord(unit);
            RenderSection("Artwork");

            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name == "ArticleImageTemplate-Output-EncyclopediaImagePath-Background"
                );
            Assert.AreSame(assets.GetTexture(address), background.texture);
        }

        [TestCase("CapitalShip", "DisplayImagePath", "Fleet", 6, 11, 122, 50, 132, 266)]
        [TestCase("CapitalShip", "SmallDisplayImagePath", "Fleet", 32, 101, 61, 23, 132, 266)]
        [TestCase(
            "CapitalShip",
            "BattleResultImagePath",
            "Battle result",
            46,
            127,
            122,
            50,
            400,
            310
        )]
        [TestCase("Starfighter", "DisplayImagePath", "Status", 244, 40, 126, 48, 379, 272)]
        [TestCase("Starfighter", "SmallDisplayImagePath", "Fleet", 32, 102, 61, 23, 132, 266)]
        [TestCase(
            "Starfighter",
            "BattleResultImagePath",
            "Battle result",
            46,
            127,
            122,
            50,
            400,
            310
        )]
        public void Render_ShipGameplayOutput_UsesGameplayWindowBackdropAndCrop(
            string kind,
            string member,
            string context,
            int x,
            int y,
            int width,
            int height,
            int backgroundWidth,
            int backgroundHeight
        )
        {
            FactionTheme theme = SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            project.SetField(
                unit.GetField("BackgroundImagePath"),
                unit.GetField("EncyclopediaImagePath").Value
            );
            SelectRecord(unit);
            RenderSection("Artwork");
            string address = context switch
            {
                "Fleet" => theme.StrategyWindows.Fleet.DetailBackgroundImagePath,
                "Status" => theme.StrategyWindows.Status.BackgroundImagePath,
                _ => theme.StrategyWindows.BattleAlert.ResultListBackgroundImagePath,
            };
            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name == "ArticleImageTemplate-Output-" + member + "-Background"
                );

            Assert.AreSame(assets.GetTexture(address), background.texture);
            Rect expected = new(
                x / (float)backgroundWidth,
                1f - (y + height) / (float)backgroundHeight,
                width / (float)backgroundWidth,
                height / (float)backgroundHeight
            );
            Assert.That(background.uvRect, Is.EqualTo(expected));
        }

        [TestCase("CapitalShip", 0)]
        [TestCase("CapitalShip", 1)]
        [TestCase("CapitalShip", 2)]
        [TestCase("Starfighter", 0)]
        [TestCase("Starfighter", 1)]
        [TestCase("Starfighter", 2)]
        public void Render_ShipStateSize_UsesMatchingGameplayBackdrop(string kind, int size)
        {
            FactionTheme theme = SetGameplayWindowBackgrounds();
            string address =
                size == 2 ? theme.StrategyWindows.BattleAlert.ResultListBackgroundImagePath
                : kind == "Starfighter" && size == 1
                    ? theme.StrategyWindows.Status.BackgroundImagePath
                : theme.StrategyWindows.Fleet.DetailBackgroundImagePath;
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize" + size)
                .onClick.Invoke();

            RawImage[] backgrounds = view.GetComponentsInChildren<RawImage>()
                .Where(image =>
                    image.name.StartsWith("ArticleImageTemplate-State-", StringComparison.Ordinal)
                    && image.name.EndsWith("-Background", StringComparison.Ordinal)
                )
                .ToArray();
            Assert.IsNotEmpty(backgrounds);
            foreach (RawImage background in backgrounds)
                Assert.AreSame(assets.GetTexture(address), background.texture, background.name);
        }

        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_ShipLargeTravel_UsesTheAuthoredTravelFrame(string kind)
        {
            SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize1")
                .onClick.Invoke();

            const string prefix = "ArticleImageTemplate-State-Travel-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage backing = images.Single(image => image.name == prefix + "Backing");
            RawImage entity = images.Single(image => image.name == prefix + "Entity");
            RawImage travel = images.Single(image => image.name == prefix + "Overlay-0");
            RectInt bounds = UILayout.GetSourceRect(backing.rectTransform);
            ContentPackEditorFieldMetadata.TryGetExpectedImageDimensions(
                unit.GetField("InTransitImagePath"),
                out Vector2Int expected
            );

            Assert.That(
                bounds.width / (float)bounds.height,
                Is.EqualTo(expected.x / (float)expected.y).Within(0.02f)
            );
            Assert.AreEqual(new Rect(0, 0, 1, 1), entity.uvRect);
            Assert.AreEqual(new Rect(0, 0, 1, 1), travel.uvRect);
            RectInt entityBounds = UILayout.GetSourceRect(entity.rectTransform);
            RectInt travelBounds = UILayout.GetSourceRect(travel.rectTransform);
            Assert.AreEqual(bounds, travelBounds);
            if (kind == "CapitalShip")
                Assert.AreEqual(bounds, entityBounds);
            else
            {
                Assert.Less(entityBounds.height, bounds.height);
                Assert.That(entityBounds.center.x, Is.EqualTo(bounds.center.x).Within(0.5f));
                Assert.That(entityBounds.center.y, Is.EqualTo(bounds.center.y).Within(0.5f));
            }
        }

        [TestCase("FleetWindow", "DetailItemsScrollArea", 0)]
        [TestCase("BattleAlertWindow", "ResultRowsScrollArea", 2)]
        public void Render_ShipGameplayStates_AfterWindowPreviewScroll_PreservesBackgroundCrop(
            string windowName,
            string scrollName,
            int size
        )
        {
            SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SelectRecord(unit);
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize" + size)
                .onClick.Invoke();
            Rect expected = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "ArticleImageTemplate-State-Normal-Background")
                .uvRect;
            ContentEditorArtworkWindowPreview preview =
                view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                    .Single(item => item.name == "ArtworkWindowPreview");
            ScrollAreaView scroll = preview
                .transform.Find(windowName)
                .GetComponentsInChildren<ScrollAreaView>(true)
                .Single(item => item.name == scrollName);
            scroll.SetContentHeight(400, 50, true);
            scroll.AlignContentTop(30);
            Assert.Greater(scroll.ContentRoot.anchoredPosition.y, 0);

            view.Refresh();

            foreach (
                RawImage background in view.GetComponentsInChildren<RawImage>()
                    .Where(image =>
                        image.name.StartsWith(
                            "ArticleImageTemplate-State-",
                            StringComparison.Ordinal
                        ) && image.name.EndsWith("-Background", StringComparison.Ordinal)
                    )
            )
                Assert.AreEqual(expected, background.uvRect, background.name);
        }

        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_ShipGameplayArtwork_MalformedImageAddress_ShowsUnavailableSlot(
            string kind
        )
        {
            SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            unit.GetField("SmallDisplayImagePath").XmlElement.Value = "Pack/../../outside";
            SelectRecord(unit);

            RenderSection("Artwork");

            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Image unavailable")
            );
        }

        [TestCase("CapitalShip", "SmallDisplayImagePath")]
        [TestCase("CapitalShip", "DisplayImagePath")]
        [TestCase("Starfighter", "DisplayImagePath")]
        [TestCase("Starfighter", "BattleResultImagePath")]
        public void Render_GameplayArtworkRenamedHierarchy_PreservesTheBackground(
            string kind,
            string member
        )
        {
            SetGameplayWindowBackgrounds();
            SelectRecord(GetArtworkUnit(kind));
            RenderSection("Artwork");
            string name = "ArticleImageTemplate-Output-" + member + "-Background";
            RawImage original = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == name);
            Texture expected = original.texture;
            Rect uv = original.uvRect;
            ContentEditorArtworkWindowPreview windows =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>(true);
            foreach (Transform child in windows.GetComponentsInChildren<Transform>(true))
                child.name = "Renamed " + child.GetEntityId();

            view.Refresh();

            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == name);
            Assert.AreSame(expected, background.texture);
            Assert.AreEqual(uv, background.uvRect);
        }

        [Test]
        public void Render_OfficerArtwork_AppliesRuntimeBackgroundsToApplicableOutputs()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer" && record.Catalog.Faction == "Alliance");
            SetFactionArtworkBackground(
                "OfficerBackgroundImagePath",
                unit.GetField("EncyclopediaImagePath").Value
            );
            string compactBackgroundAddress = unit.GetField("SmallDisplayImagePath").Value;
            SetFactionPersonnelBackground(compactBackgroundAddress);
            SelectRecord(unit);
            RenderSection("Artwork");

            string[] backgrounds = view.GetComponentsInChildren<RawImage>()
                .Where(image => image.name.EndsWith("-Background", StringComparison.Ordinal))
                .Select(image => image.name)
                .ToArray();

            CollectionAssert.DoesNotContain(
                backgrounds,
                "ArticleImageTemplate-Output-MessageImagePath-Background"
            );
            CollectionAssert.Contains(
                backgrounds,
                "ArticleImageTemplate-Output-EncyclopediaImagePath-Background"
            );
            CollectionAssert.DoesNotContain(
                backgrounds,
                "ArticleImageTemplate-Output-DisplayImagePath-Background"
            );
            CollectionAssert.Contains(
                backgrounds,
                "ArticleImageTemplate-Output-SmallDisplayImagePath-Background"
            );
            RawImage compactBackground = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name == "ArticleImageTemplate-Output-SmallDisplayImagePath-Background"
                );
            Assert.AreSame(assets.GetTexture(compactBackgroundAddress), compactBackground.texture);
            CollectionAssert.Contains(backgrounds, "ArticleImageTemplate-State-Normal-Background");
            RawImage stateBackground = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "ArticleImageTemplate-State-Normal-Background");
            Assert.AreSame(assets.GetTexture(compactBackgroundAddress), stateBackground.texture);
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        [TestCase("Building")]
        public void Render_UnitDisplayArtwork_UsesStatusWindowBackdropAndCrop(string kind)
        {
            FactionTheme theme = SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = GetArtworkUnit(kind);
            SelectRecord(unit);
            RenderSection("Artwork");
            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name == "ArticleImageTemplate-Output-DisplayImagePath-Background"
                );
            Texture2D entity = assets.GetTexture(unit.GetField("DisplayImagePath").Value);
            Texture2D backdrop = assets.GetTexture(
                theme.StrategyWindows.Status.BackgroundImagePath
            );
            RectInt slot = new(244, 20, 126, 88);
            Vector2Int size = UILayout.GetFittedImageSize(entity, slot);
            int x = slot.x + (slot.width - size.x) / 2;
            int y = slot.y + (slot.height - size.y) / 2;
            Vector2Int backdropSize = UILayout.GetTextureSourceSize(backdrop);

            Assert.AreSame(backdrop, background.texture);
            Assert.AreEqual(
                new Rect(
                    x / (float)backdropSize.x,
                    1f - (y + size.y) / (float)backdropSize.y,
                    size.x / (float)backdropSize.x,
                    size.y / (float)backdropSize.y
                ),
                background.uvRect
            );
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        [TestCase("Building")]
        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_MessageArtwork_LeavesReportSpecificBackgroundUnassigned(string kind)
        {
            SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = GetArtworkUnit(kind);
            SelectRecord(unit);
            RenderSection("Artwork");

            Assert.IsFalse(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name == "ArticleImageTemplate-Output-MessageImagePath-Background"
                    )
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Message backgrounds depend on the report.")
            );
        }

        [TestCase("Officer", false)]
        [TestCase("Officer", true)]
        [TestCase("CapitalShip", false)]
        [TestCase("CapitalShip", true)]
        [TestCase("Starfighter", false)]
        [TestCase("Starfighter", true)]
        public void Render_UnitInspectorArtwork_UsesTheEncyclopediaBackground(
            string kind,
            bool sharedImage
        )
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            string address = unit.GetField("SmallDisplayImagePath").Value;
            project.SetField(unit.GetField("BackgroundImagePath"), address);
            if (sharedImage)
                project.SetField(
                    unit.GetField("DisplayImagePath"),
                    unit.GetField("EncyclopediaImagePath").Value
                );
            SelectRecord(unit);
            RenderSection("General");

            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "ArticleImageTemplate-Unit-preview-Background");
            Assert.AreSame(assets.GetTexture(address), background.texture);
            Assert.AreEqual(new Rect(0, 0, 1, 1), background.uvRect);
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        public void Render_CompactUnitBackdrop_StretchesTheFullCardTexture(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            string address = unit.GetField("EncyclopediaImagePath").Value;
            SetFactionPersonnelBackground(address);
            if (string.IsNullOrWhiteSpace(unit.GetField("SmallDisplayImagePath").Value))
                project.SetField(
                    unit.GetField("SmallDisplayImagePath"),
                    unit.GetField("DisplayImagePath").Value
                );
            SelectRecord(unit);
            RenderSection("Artwork");

            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name == "ArticleImageTemplate-Output-SmallDisplayImagePath-Background"
                );
            Assert.AreSame(assets.GetTexture(address), background.texture);
            Assert.AreEqual(new Rect(0, 0, 1, 1), background.uvRect);
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        [TestCase("Regiment")]
        [TestCase("Building")]
        public void GetArtworkCutBackground_LargeUnitCut_UsesStatusWindowBackdrop(string kind)
        {
            FactionTheme theme = SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = GetArtworkUnit(kind);
            SelectRecord(unit);
            RenderSection("Artwork");
            ContentPackEditorField field = unit.GetField("DisplayImagePath");
            var background = view.GetArtworkCutBackground(field, new Vector2Int(360, 360));

            Assert.AreSame(
                assets.GetTexture(theme.StrategyWindows.Status.BackgroundImagePath),
                background.Texture
            );
            Assert.AreEqual(
                new Rect(267f / 379, 1f - 104f / 272, 80f / 379, 80f / 272),
                background.Uv
            );
        }

        [TestCase("Officer")]
        [TestCase("SpecialForce")]
        public void Render_LargePersonnelState_UsesStatusWindowBackdrop(string kind)
        {
            FactionTheme theme = SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize1")
                .onClick.Invoke();

            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "ArticleImageTemplate-State-Normal-Background");
            Assert.AreSame(
                assets.GetTexture(theme.StrategyWindows.Status.BackgroundImagePath),
                background.texture
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_FacilityTransitArtwork_UsesDefenseTransitBackdrop(bool hasOverlay)
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Building");
            string address = unit.GetField("DisplayImagePath").Value;
            project.SetField(
                unit.GetField("InTransitSmallImagePath"),
                hasOverlay ? address : string.Empty
            );
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            theme.Element.Element("StrategyWindows")?.Remove();
            theme.Element.Add(
                new XElement(
                    "StrategyWindows",
                    new XElement("Defense", new XElement("EnrouteBackgroundImagePath", address))
                )
            );
            SelectRecord(unit);
            RenderSection("Artwork");

            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "ArticleImageTemplate-State-Travel-Background");
            Assert.AreSame(assets.GetTexture(address), background.texture);
            Assert.AreEqual(new Rect(0, 0, 1, 1), background.uvRect);
        }

        [TestCase(800)]
        [TestCase(340)]
        public void Render_UnitArtworkBackgroundToggles_AlignCaptionToRightInset(int width)
        {
            SetGameplayWindowBackgrounds();
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SetFactionArtworkBackground(
                "StarfighterBackgroundImagePath",
                unit.GetField("EncyclopediaImagePath").Value
            );
            SelectRecord(unit);
            RenderSection("Artwork");
            Canvas.ForceUpdateCanvases();

            UICheckboxView[] toggles = view.GetComponentsInChildren<ContentEditorCardView>()
                .SelectMany(card => card.GetComponentsInChildren<UICheckboxView>())
                .ToArray();
            Assert.AreEqual(3, toggles.Length);
            foreach (UICheckboxView toggle in toggles)
            {
                TMP_Text label = toggle.GetComponentInChildren<TMP_Text>();
                RectInt labelBounds = UILayout.GetSourceRect(label.rectTransform);
                RectInt toggleBounds = UILayout.GetSourceRect((RectTransform)toggle.transform);
                float cardWidth = ((RectTransform)toggle.transform.parent).rect.width;
                Assert.AreEqual(
                    ContentEditorCardView.ContentInset,
                    cardWidth - toggleBounds.xMin - labelBounds.xMax,
                    1,
                    toggle.name
                );
                Assert.AreEqual(label.GetPreferredValues(label.text).x, labelBounds.width, 1);
            }
        }

        [Test]
        public void Render_UnitArtworkBackgroundToggles_ChangeOnlyTheirOwnPreviewSection()
        {
            SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SetFactionArtworkBackground(
                "StarfighterBackgroundImagePath",
                unit.GetField("EncyclopediaImagePath").Value
            );
            SelectRecord(unit);
            RenderSection("Artwork");
            string[] documentText = project.Documents.Select(document => document.Text).ToArray();
            UICheckboxView outputToggle = view.GetComponentsInChildren<UICheckboxView>()
                .Single(toggle => toggle.name == "ImagesBackgroundToggle");
            UICheckboxView illustrationToggle = view.GetComponentsInChildren<UICheckboxView>()
                .Single(toggle => toggle.name == "IllustrationBackgroundToggle");
            UICheckboxView stateToggle = view.GetComponentsInChildren<UICheckboxView>()
                .Single(toggle => toggle.name == "GameplayStatesBackgroundToggle");
            Assert.IsTrue(outputToggle.IsChecked);
            Assert.IsTrue(illustrationToggle.IsChecked);
            Assert.IsTrue(stateToggle.IsChecked);

            outputToggle.GetComponent<Toggle>().isOn = false;
            Canvas.ForceUpdateCanvases();

            Assert.IsFalse(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.EndsWith(
                            "Output-DisplayImagePath-Background",
                            StringComparison.Ordinal
                        )
                    )
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.EndsWith(
                            "Output-EncyclopediaImagePath-Background",
                            StringComparison.Ordinal
                        )
                    )
            );
            illustrationToggle.GetComponent<Toggle>().isOn = false;
            Canvas.ForceUpdateCanvases();

            Assert.IsFalse(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.EndsWith(
                            "Output-EncyclopediaImagePath-Background",
                            StringComparison.Ordinal
                        )
                    )
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.Contains("State-", StringComparison.Ordinal)
                        && image.name.EndsWith("-Background", StringComparison.Ordinal)
                    )
            );
            stateToggle.GetComponent<Toggle>().isOn = false;
            Canvas.ForceUpdateCanvases();

            Assert.IsFalse(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.Contains("State-", StringComparison.Ordinal)
                        && image.name.EndsWith("-Background", StringComparison.Ordinal)
                    )
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.EndsWith(
                            "Output-SmallDisplayImagePath-Entity",
                            StringComparison.Ordinal
                        )
                    )
            );
            CollectionAssert.AreEqual(
                documentText,
                project.Documents.Select(document => document.Text).ToArray()
            );
            Assert.IsNull(unit.Element.Element("UseArtworkBackground"));
        }

        [Test]
        public void Render_ShipStateSize_ShowsOnlyTheSelectedTravelOutput()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "CapitalShip" && record.Catalog.Faction == "Alliance"
                );
            SelectRecord(unit);
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize2")
                .onClick.Invoke();

            string[] fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(field => field.Field.MemberName)
                .ToArray();
            CollectionAssert.Contains(fields, "BattleResultInTransitImagePath");
            CollectionAssert.DoesNotContain(fields, "InTransitSmallImagePath");
            CollectionAssert.DoesNotContain(fields, "InTransitImagePath");
        }

        [TestCase("CapitalShip", 0)]
        [TestCase("CapitalShip", 1)]
        [TestCase("CapitalShip", 2)]
        [TestCase("Starfighter", 0)]
        [TestCase("Starfighter", 1)]
        [TestCase("Starfighter", 2)]
        public void Render_ShipStateSizeChange_PreservesScrollOffset(string kind, int size)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");
            ScrollAreaLayout fields = view.GetComponent<ScrollAreaLayout>();
            ((RectTransform)fields.transform).SetSizeWithCurrentAnchors(
                RectTransform.Axis.Vertical,
                240
            );
            if (size == 0)
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "UnitArtworkSize1")
                    .onClick.Invoke();
            Canvas.ForceUpdateCanvases();
            fields.ScrollArea.AlignContentTop(200);
            float offset = fields.ScrollArea.ContentRoot.anchoredPosition.y;
            Assert.Greater(offset, 0);

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize" + size)
                .onClick.Invoke();
            Canvas.ForceUpdateCanvases();

            Assert.AreEqual(offset, fields.ScrollArea.ContentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void Render_UnitArtworkMissingOutput_ShowsAnEmptyImageSlot()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "CapitalShip" && record.Catalog.Faction == "Alliance"
                );
            Assert.IsTrue(string.IsNullOrWhiteSpace(unit.GetField("MessageImagePath").Value));
            SelectRecord(unit);
            RenderSection("Artwork");

            Assert.IsTrue(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.Contains(
                            "Output-MessageImagePath-Backing",
                            StringComparison.Ordinal
                        )
                    )
            );
            ContentEditorFieldView message = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "MessageImagePath");
            Assert.AreEqual(40, UILayout.GetSourceRect((RectTransform)message.transform).height);
            Assert.AreEqual(
                "Choose image...",
                message
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.transform.parent.GetComponent<Button>() != null)
                    .text
            );
        }

        [Test]
        public void Render_UnitArtworkMissingOutputs_PlacesActionsBelowTheEmptySlots()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Regiment" && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");

            RectInt message = UILayout.GetSourceRect(
                (RectTransform)
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Single(field => field.Field.MemberName == "MessageImagePath")
                        .transform
            );
            RectInt small = UILayout.GetSourceRect(
                (RectTransform)
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Single(field => field.Field.MemberName == "SmallDisplayImagePath")
                        .transform
            );

            RawImage[] slots = view.GetComponentsInChildren<RawImage>();
            RectInt messageSlot = UILayout.GetSourceRect(
                slots
                    .Single(image =>
                        image.name.EndsWith(
                            "Output-MessageImagePath-Backing",
                            StringComparison.Ordinal
                        )
                    )
                    .rectTransform
            );
            RectInt smallSlot = UILayout.GetSourceRect(
                slots
                    .Single(image =>
                        image.name.EndsWith(
                            "Output-SmallDisplayImagePath-Backing",
                            StringComparison.Ordinal
                        )
                    )
                    .rectTransform
            );
            Assert.GreaterOrEqual(message.y, messageSlot.yMax);
            Assert.GreaterOrEqual(small.y, smallSlot.yMax);
        }

        [Test]
        public void Render_UnitArtworkBackground_AlignsPreviewAndStatusToLeftEdge()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SetFactionArtworkBackground(
                "StarfighterBackgroundImagePath",
                unit.GetField("EncyclopediaImagePath").Value
            );
            SelectRecord(unit);
            RenderSection("Artwork");

            ContentEditorCardView card = view.GetComponentsInChildren<ContentEditorCardView>()
                .Single(item => item.name.EndsWith("-Background", StringComparison.Ordinal));
            RawImage preview = card.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "EffectiveBackground-BackgroundImagePath",
                        StringComparison.Ordinal
                    )
                );
            TMP_Text status = card.GetComponentsInChildren<TMP_Text>()
                .Single(label =>
                    label.text.StartsWith("Using faction default", StringComparison.Ordinal)
                );
            RectInt previewBounds = UILayout.GetSourceRect(preview.rectTransform);
            RectInt statusBounds = UILayout.GetSourceRect(status.rectTransform);
            ContentEditorFieldView field = card.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(item =>
                    item.Field.MemberName == ContentEditorUnitArtworkLayout.BackgroundMember
                );
            RectInt fieldBounds = UILayout.GetSourceRect((RectTransform)field.transform);
            Button action = field.GetComponentsInChildren<Button>().Single();

            Assert.AreEqual(ContentEditorCardView.ContentInset, previewBounds.x);
            Assert.AreEqual(previewBounds.x, statusBounds.x);
            Assert.AreEqual(previewBounds.x, fieldBounds.x);
            Assert.AreEqual(previewBounds.width, fieldBounds.width);
            Assert.GreaterOrEqual(fieldBounds.y, statusBounds.yMax);
            Assert.AreEqual(
                "Override background...",
                action.GetComponentInChildren<TMP_Text>().text
            );
            Assert.IsFalse(
                field
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Single(text => text.name == "SelectedMedia")
                    .gameObject.activeSelf
            );
        }

        [Test]
        public void Render_UnitArtworkImages_AlignsCaptionWithPreviewLeftEdge()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer");
            SelectRecord(unit);
            RenderSection("Artwork");

            ContentEditorCardView card = view.GetComponentsInChildren<ContentEditorCardView>()
                .Single(item => item.name.EndsWith("-Images", StringComparison.Ordinal));
            RawImage preview = card.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith("Output-DisplayImagePath-Backing", StringComparison.Ordinal)
                );
            TMP_Text caption = card.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.text == "Display (360 × 360)");

            Assert.AreEqual(
                UILayout.GetSourceRect(preview.rectTransform).x,
                UILayout.GetSourceRect(caption.rectTransform).x
            );
            Assert.Less(
                UILayout.GetSourceRect(caption.rectTransform).y,
                UILayout.GetSourceRect(preview.rectTransform).y
            );
        }

        [Test]
        public void Render_OfficerArtworkImages_PacksDisplayAndSmallDisplayWithoutColumnGap()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer");
            SelectRecord(unit);
            RenderSection("Artwork");

            RectInt display = UILayout.GetSourceRect(
                view.GetComponentsInChildren<RawImage>()
                    .Single(image =>
                        image.name.EndsWith(
                            "Output-DisplayImagePath-Backing",
                            StringComparison.Ordinal
                        )
                    )
                    .rectTransform
            );
            RectInt small = UILayout.GetSourceRect(
                view.GetComponentsInChildren<RawImage>()
                    .Single(image =>
                        image.name.EndsWith(
                            "Output-SmallDisplayImagePath-Backing",
                            StringComparison.Ordinal
                        )
                    )
                    .rectTransform
            );

            Assert.AreEqual(display.y, small.y);
            Assert.AreEqual(16, small.x - display.xMax);
        }

        [Test]
        public void Render_OfficerArtworkImages_AlignsActionsWithinEachGalleryRow()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer");
            SelectRecord(unit);
            RenderSection("Artwork");

            int displayActionY = UILayout
                .GetSourceRect(
                    (RectTransform)
                        view.GetComponentsInChildren<ContentEditorFieldView>()
                            .Single(field => field.Field.MemberName == "DisplayImagePath")
                            .transform
                )
                .y;
            int smallActionY = UILayout
                .GetSourceRect(
                    (RectTransform)
                        view.GetComponentsInChildren<ContentEditorFieldView>()
                            .Single(field => field.Field.MemberName == "SmallDisplayImagePath")
                            .transform
                )
                .y;

            Assert.AreEqual(displayActionY, smallActionY);
        }

        [Test]
        public void Render_OfficerAudio_KeepsTheRowsInsideTheAudioViewport()
        {
            SelectRecord(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First()
            );
            RenderSection("Audio");
            Canvas.ForceUpdateCanvases();

            var scroll = view.GetComponent<ScrollAreaLayout>().ScrollArea;
            var rows = scroll.ContentRoot.GetComponentsInChildren<ContentEditorAudioRowView>();
            Assert.That(rows, Is.Not.Empty);
            foreach (var row in rows)
            {
                var rect = (RectTransform)row.transform;
                Assert.That(rect.parent, Is.SameAs(scroll.ContentRoot));
                Assert.That(rect.rect.width, Is.EqualTo(scroll.ViewportWidth).Within(1));
            }
        }

        [Test]
        public void Render_OfficerAudio_UsesCompactRowsForVoiceFileLists()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer" && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Audio");

            var audio = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Where(row => !row.IsHeading && row.Clip.IsSlot)
                .ToArray();
            Assert.IsNotEmpty(audio);
            Assert.IsTrue(
                audio.All(row => UILayout.GetSourceRect((RectTransform)row.transform).height <= 64)
            );
            Assert.IsTrue(audio.All(row => row.GetComponentInChildren<TMP_InputField>() == null));
            ContentPackEditorField removable = audio[0].Clip.Field;
            int before = removable.Values.Count;
            view.AudioLibrary.Requested += (clip, action) =>
            {
                if (action == ContentEditorAudioAction.Remove)
                    project.RemoveAudioClip(clip.Field, clip.Index);
            };
            audio[0].transform.Find("Remove").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(before - 1, removable.Values.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_OfficerWithoutAudio_OffersAllVoiceCategoriesAndFileImport(
            bool newlyCreated
        )
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            ContentPackEditorRecord unit = newlyCreated
                ? project.AddUnit(catalog)
                : catalog.Records.First();
            XDocument xml = XDocument.Parse(catalog.Document.Text);
            xml.Root.Elements()
                .Single(element => element.Element("TypeID")?.Value == unit.ID)
                .Element("VoiceSet")
                ?.Remove();
            project.SetDocumentText(catalog.Document, xml.ToString());
            string before = catalog.Document.Text;
            ContentPackEditorField requested = null;
            view.AudioLibrary.Requested += (clip, action) =>
            {
                Assert.AreEqual(ContentEditorAudioAction.Add, action);
                requested = clip.Field;
            };

            SelectRecord(unit);
            RenderSection("Audio");

            var search = view.AudioLibrary.GetComponentInChildren<TMP_InputField>();
            var fields = view.AudioLibrary.Fields;
            CollectionAssert.AreEquivalent(
                Enum.GetNames(typeof(OfficerVoiceLineType)),
                fields.Select(field => field.MemberName)
            );
            foreach (var field in fields)
            {
                search.text = field.Caption;
                var row = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                    .Single(item => !item.IsHeading && item.Clip.Field == field);
                Assert.IsNull(row.GetComponentInChildren<TMP_InputField>());
                Assert.AreEqual("No clip", row.Clip.FileName);
                Assert.IsFalse(row.transform.Find("Play").GetComponent<Button>().interactable);
                row.transform.Find("Replace").GetComponent<Button>().onClick.Invoke();
                Assert.AreSame(field, requested);
            }
            Assert.AreEqual(before, catalog.Document.Text);
        }

        [TestCase("PlanetSector", 420)]
        [TestCase("PlanetSector", 1000)]
        [TestCase("Planet", 420)]
        [TestCase("Planet", 1000)]
        public void Render_MapIdentityHelp_KeepsTheWholeIconInsideItsRow(string kind, int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .Where(catalog => catalog.IsMap)
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(item => item.Planets))
                )
                .First(item => item.Kind == kind);

            SelectRecord(record);

            ContentEditorFieldView identity = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field.MemberName == "TypeID");
            HelpTooltipView help = identity.GetComponentInChildren<HelpTooltipView>();
            Assert.IsNotNull(help);
            RectInt bounds = UILayout.GetSourceRect((RectTransform)help.transform);
            Rect row = ((RectTransform)identity.transform).rect;
            Assert.GreaterOrEqual(bounds.xMin, 0);
            Assert.GreaterOrEqual(bounds.yMin, 0);
            Assert.LessOrEqual(bounds.xMax, row.width);
            Assert.LessOrEqual(bounds.yMax, row.height);
        }

        [Test]
        public void Render_UnitArtworkImages_UsesCurrentOutputTexture()
        {
            SetGameplayWindowBackgrounds();
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            string backgroundAddress = unit.GetField("EncyclopediaImagePath").Value;
            string smallAddress = unit.GetField("SmallDisplayImagePath").Value;
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            ContentPackEditorField defaultBackground = ContentEditorContentSections
                .FactionArtworkFields(theme)
                .Single(field => field.MemberName == "StarfighterBackgroundImagePath");
            project.SetField(defaultBackground, backgroundAddress);
            SelectRecord(unit);
            RenderSection("Artwork");

            Texture2D smallTexture = assets.GetTexture(smallAddress);
            RawImage small = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "Output-SmallDisplayImagePath-Entity",
                        StringComparison.Ordinal
                    )
                );
            RawImage background = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "Output-SmallDisplayImagePath-Background",
                        StringComparison.Ordinal
                    )
                );
            Assert.AreSame(smallTexture, small.texture);
            Assert.AreEqual(new Rect(0, 0, 1, 1), small.uvRect);
            Assert.IsNotNull(background.texture);
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Small display (297 × 113)")
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.StartsWith("Message (", StringComparison.Ordinal))
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.StartsWith("Display (", StringComparison.Ordinal))
            );
        }

        [Test]
        public void Render_HeadquartersGeneral_ShowsIconAndIdentityFields()
        {
            ContentPackEditorRecord headquarters = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(ContentEditorUnitArtworkLayout.IsHeadquartersIcon);
            SelectRecord(headquarters);
            RenderSection("General");

            CollectionAssert.AreEquivalent(
                new[] { "TypeID", "DisplayName" },
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(field => field.Field.MemberName)
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.texture != null
                        && image.name.EndsWith("Headquarters-Entity", StringComparison.Ordinal)
                    )
            );
        }

        [Test]
        public void Render_HeadquartersArtwork_ShowsOnlyCompleteIconUses()
        {
            ContentPackEditorRecord headquarters = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(ContentEditorUnitArtworkLayout.IsHeadquartersIcon);
            ContentPackEditorRecord facility = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Building"
                    && !ContentEditorUnitArtworkLayout.IsHeadquartersIcon(record)
                );
            project.SetField(
                headquarters.GetField("DisplayImagePath"),
                facility.GetField("DisplayImagePath").Value
            );
            SelectRecord(headquarters);
            RenderSection("Artwork");

            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            CollectionAssert.AreEquivalent(
                new[] { "DisplayImagePath", "SmallDisplayImagePath", "InTransitSmallImagePath" },
                fields.Select(field => field.Field.MemberName).ToArray()
            );
            Assert.IsFalse(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name == "GenerateArtworkCuts")
            );
            RawImage entity = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith("Output-DisplayImagePath-Entity", StringComparison.Ordinal)
                );
            RawImage backing = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith("Output-DisplayImagePath-Backing", StringComparison.Ordinal)
                );
            RectInt entityBounds = UILayout.GetSourceRect(entity.rectTransform);
            RectInt backingBounds = UILayout.GetSourceRect(backing.rectTransform);

            Assert.AreEqual(new Rect(0, 0, 1, 1), entity.uvRect);
            Assert.AreEqual(backingBounds.width, entityBounds.width);
            Assert.Less(entityBounds.height, backingBounds.height);
            Assert.AreEqual(
                backingBounds.y + (backingBounds.height - entityBounds.height) / 2,
                entityBounds.y
            );
        }

        [TestCase("Officer")]
        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        [TestCase("Regiment")]
        [TestCase("SpecialForce")]
        [TestCase("Building")]
        public void Render_UnitGameplayStates_PlacesCombinedPreviewLastWithLayerEditing(string kind)
        {
            ContentPackEditorRecord unit = GetArtworkUnit(kind);
            SelectRecord(unit);
            RenderSection("Artwork");

            Button button = view.GetComponentsInChildren<Button>()
                .Single(control => control.name == "EditCombinedLayers");
            Assert.AreEqual("Edit layers", button.GetComponentInChildren<TMP_Text>().text);
            string[] captions =
            {
                "Normal",
                "Travel",
                "In transit",
                "In transit (Fleet)",
                "In transit (Defense)",
                "Injured",
                "Damaged",
                "Captured",
                "Combined",
                "Travel + injured",
                "Travel + damaged",
                "In transit + injured + captured",
            };
            TMP_Text[] states = view.GetComponentsInChildren<TMP_Text>()
                .Where(label => captions.Contains(label.text))
                .OrderBy(label => UILayout.GetSourceRect(label.rectTransform).y)
                .ThenBy(label => UILayout.GetSourceRect(label.rectTransform).x)
                .ToArray();
            TMP_Text combined = states.Single(label =>
                label.text == "Combined" || label.text.Contains(" + ")
            );
            Assert.AreSame(combined, states.Last());
        }

        [Test]
        public void Render_SpecialForceTravelState_MatchesRuntimeLayering()
        {
            string backgroundAddress = SetOfficerSharedTravelBackground();
            ContentPackEditorRecord unit = GetArtworkUnit("SpecialForce");
            ContentPackEditorField travelField = unit.GetField("InTransitSmallImagePath");
            string travel = unit.GetField("SmallDisplayImagePath").Value;
            project.SetField(travelField, travel);
            SelectRecord(unit);
            RenderSection("Artwork");

            const string prefix = "ArticleImageTemplate-State-Travel-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage background = images.Single(image => image.name == prefix + "Background");
            RawImage entity = images.Single(image => image.name == prefix + "Entity");
            RawImage travelOverlay = images.Single(image => image.name == prefix + "Overlay-0");

            Assert.AreSame(assets.GetTexture(backgroundAddress), background.texture);
            Assert.AreSame(assets.GetTexture(travel), travelOverlay.texture);
            Assert.Less(
                entity.transform.GetSiblingIndex(),
                travelOverlay.transform.GetSiblingIndex()
            );
        }

        [Test]
        public void Render_SpecialForceCompactTravelWithoutSmallArtwork_FallsBackToLargeTravel()
        {
            string backgroundAddress = SetOfficerSharedTravelBackground();
            ContentPackEditorRecord unit = GetArtworkUnit("SpecialForce");
            string travel = unit.GetField("SmallDisplayImagePath").Value;
            project.SetField(unit.GetField("InTransitSmallImagePath"), string.Empty);
            project.SetField(unit.GetField("InTransitImagePath"), travel);
            SelectRecord(unit);
            RenderSection("Artwork");

            const string prefix = "ArticleImageTemplate-State-Travel-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage background = images.Single(image => image.name == prefix + "Background");
            RawImage entity = images.Single(image => image.name == prefix + "Entity");
            RawImage travelOverlay = images.Single(image => image.name == prefix + "Overlay-0");

            Assert.AreSame(assets.GetTexture(backgroundAddress), background.texture);
            Assert.AreSame(assets.GetTexture(travel), travelOverlay.texture);
            Assert.Less(
                entity.transform.GetSiblingIndex(),
                travelOverlay.transform.GetSiblingIndex()
            );
        }

        [TestCase("InjuredImagePath")]
        [TestCase("CapturedOverlayImagePath")]
        [TestCase("InTransitImagePath")]
        [TestCase("InTransitSmallImagePath")]
        public void Render_OfficerStatusArtwork_BulkActionTargetsSelectedStatus(string member)
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            project.SetField(unit.GetField(member), unit.GetField("SmallDisplayImagePath").Value);
            ContentPackEditorField requested = null;
            view.OfficerStatusArtworkRequested += field => requested = field;
            SelectRecord(unit);
            RenderSection("Artwork");
            if (member == "InTransitImagePath")
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "UnitArtworkSize1")
                    .onClick.Invoke();
            Button apply = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ApplyOfficerArtwork-" + member);

            apply.onClick.Invoke();

            Assert.IsTrue(apply.interactable);
            Assert.AreEqual("Apply to all", apply.GetComponentInChildren<TMP_Text>().text);
            Assert.AreEqual(member, requested.MemberName);
            Assert.AreSame(unit.Element, requested.Record.Element);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_OfficerStatusCardWidth_FitsBulkActionWithoutOverlappingImageChooser(
            bool large
        )
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            string member = large ? "InTransitImagePath" : "InjuredImagePath";
            project.SetField(unit.GetField(member), unit.GetField("SmallDisplayImagePath").Value);
            SelectRecord(unit);
            RenderSection("Artwork");
            if (large)
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "UnitArtworkSize1")
                    .onClick.Invoke();
            Button apply = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ApplyOfficerArtwork-" + member);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == member);
            Button choose = field
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>()?.text == "Change effect..."
                );
            RectInt applyBounds = UILayout.GetSourceRect((RectTransform)apply.transform);
            RectInt chooseBounds = UILayout.GetSourceRect(
                (RectTransform)choose.transform,
                apply.transform.parent
            );
            RectInt fieldBounds = UILayout.GetSourceRect(
                (RectTransform)field.transform,
                apply.transform.parent
            );

            if (large)
                Assert.GreaterOrEqual(applyBounds.y, chooseBounds.yMax);
            else
            {
                Assert.AreEqual(chooseBounds.y, applyBounds.y);
                Assert.GreaterOrEqual(applyBounds.x, chooseBounds.xMax);
            }
            Assert.LessOrEqual(applyBounds.xMax, fieldBounds.xMax);
        }

        [Test]
        public void Render_SwitchFromOfficerToShip_HidesOfficerBulkActions()
        {
            SelectRecord(GetArtworkUnit("Officer"));
            RenderSection("Artwork");
            SelectRecord(GetArtworkUnit("CapitalShip"));
            RenderSection("Artwork");

            Assert.IsFalse(
                view.GetComponentsInChildren<Button>()
                    .Any(button =>
                        button.name.StartsWith("ApplyOfficerArtwork-", StringComparison.Ordinal)
                    )
            );
        }

        [Test]
        public void Render_OfficerCombinedLayerAction_OpensPortraitInjuryAndCapture()
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            ArtworkEffectPreviewFrame? requested = null;
            view.GameplayArtworkRequested += (_, frame) => requested = frame;
            SelectRecord(unit);
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "EditCombinedLayers")
                .onClick.Invoke();

            Assert.IsTrue(requested.HasValue);
            Assert.That(
                requested.Value.Layers.All(layer =>
                    layer.Bounds.xMin >= -0.01f
                    && layer.Bounds.yMin >= -0.01f
                    && layer.Bounds.xMax <= 1.01f
                    && layer.Bounds.yMax <= 1.01f
                ),
                Is.True
            );
            CollectionAssert.IsSubsetOf(
                new[] { "Portrait", "Injured", "Captured" },
                requested.Value.Layers.Select(layer => layer.Name)
            );
        }

        [Test]
        public void Render_CombinedGameplayLayers_SupportsPixelSelectionOnTheSharedCanvas()
        {
            ArtworkEffectPreviewFrame? requested = null;
            view.GameplayArtworkRequested += (_, frame) => requested = frame;
            SelectRecord(GetArtworkUnit("Officer"));
            RenderSection("Artwork");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "EditCombinedLayers")
                .onClick.Invoke();
            Assert.IsTrue(requested.HasValue);
            ContentEditorArtworkCanvas surface =
                UIComponentTestHelper.InstantiatePrefabComponent<ContentEditorArtworkCanvas>(
                    "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
                );
            surface.transform.SetParent(canvas.transform, false);
            ((RectTransform)surface.transform).sizeDelta = new Vector2(800, 600);
            surface.Show(requested.Value, -1, true, true);
            Canvas.ForceUpdateCanvases();
            RectTransform artwork = (RectTransform)surface.transform.Find("Artwork");
            Vector2 position = RectTransformUtility.WorldToScreenPoint(
                null,
                artwork.TransformPoint(artwork.rect.center)
            );

            Assert.DoesNotThrow(() =>
                surface.OnPointerClick(
                    new PointerEventData(null)
                    {
                        position = position,
                        button = PointerEventData.InputButton.Left,
                    }
                )
            );
            Assert.IsTrue(requested.Value.Layers.All(layer => layer.Texture.isReadable));
        }

        [Test]
        public void Render_OfficerCustomLayerOrder_ShowsInjuryAboveCapture()
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            project.SetFieldValues(
                unit.GetField("ArtworkLayerOrder"),
                new[] { "Entity", "Travel", "Captured", "Damage" }
            );
            SelectRecord(unit);
            RenderSection("Artwork");

            const string prefix = "ArticleImageTemplate-State-In-transit-+-injured-+-captured-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage injury = images.Single(image => image.name == prefix + "Overlay-0");
            RawImage capture = images.Single(image => image.name == prefix + "Overlay-1");
            Assert.Greater(injury.transform.GetSiblingIndex(), capture.transform.GetSiblingIndex());
        }

        [Test]
        public void Render_StarfighterArtworkWithStates_DrawsTravelAndDamageBehindHull()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == "Starfighter" && record.Catalog.Faction == "Alliance"
                );
            SelectRecord(unit);
            RenderSection("Artwork");

            RawImage entity = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith("State-Travel-+-damaged-Entity", StringComparison.Ordinal)
                );
            RawImage travel = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "State-Travel-+-damaged-Overlay-0",
                        StringComparison.Ordinal
                    )
                );
            RawImage damage = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "State-Travel-+-damaged-Overlay-1",
                        StringComparison.Ordinal
                    )
                );

            Assert.IsNotNull(entity.texture);
            Assert.IsNotNull(travel.texture);
            Assert.IsNotNull(damage.texture);
            Assert.Less(travel.transform.GetSiblingIndex(), damage.transform.GetSiblingIndex());
            Assert.Less(damage.transform.GetSiblingIndex(), entity.transform.GetSiblingIndex());
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.text.StartsWith("Travel + damaged", StringComparison.Ordinal)
                    )
            );
        }

        [TestCase(false, "In transit")]
        [TestCase(true, "In transit (Defense)")]
        public void Render_RegimentTransit_ShowsSeparateCardsOnlyForDifferentArtwork(
            bool addOverlay,
            string expectedCaption
        )
        {
            ContentPackEditorRecord troop = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Regiment" && record.Catalog.Faction == "Alliance");
            if (addOverlay)
                project.SetField(
                    troop.GetField("InTransitSmallImagePath"),
                    troop.GetField("DisplayImagePath").Value
                );
            SelectRecord(troop);
            RenderSection("Artwork");

            string[] captions = view.GetComponentsInChildren<TMP_Text>()
                .Select(label => label.text)
                .ToArray();
            CollectionAssert.Contains(captions, expectedCaption);
            Assert.AreEqual(addOverlay, captions.Contains("In transit (Fleet)"));
        }

        [Test]
        public void Render_OfficerArtworkStates_PlacesActionsBelowMatchingPreviews()
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer" && record.Catalog.Faction == "Alliance");
            SelectRecord(unit);
            RenderSection("Artwork");

            AssertStateActionAligned("Injured", "InjuredImagePath");
            AssertStateActionAligned("Captured", "CapturedOverlayImagePath");
            RectInt[] stateBounds = new[] { "Normal", "In-transit", "Injured", "Captured" }
                .Select(state =>
                    UILayout.GetSourceRect(
                        view.GetComponentsInChildren<RawImage>()
                            .Single(image =>
                                image.name.EndsWith(
                                    "State-" + state + "-Backing",
                                    StringComparison.Ordinal
                                )
                            )
                            .rectTransform
                    )
                )
                .ToArray();
            Assert.IsTrue(stateBounds.Take(3).All(bounds => bounds.y == stateBounds[0].y));
            Assert.Greater(stateBounds[3].y, stateBounds[0].y);
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Additional state images")
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Render_OfficerCombinedState_ComposesTransitInjuryAndCapture(int travelSource)
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            string sharedTravel = SetOfficerSharedTravelBackground();
            string compact = unit.GetField("SmallDisplayImagePath").Value;
            string large = unit.GetField("DisplayImagePath").Value;
            project.SetField(
                unit.GetField("InTransitSmallImagePath"),
                travelSource == 1 ? compact : string.Empty
            );
            project.SetField(
                unit.GetField("InTransitImagePath"),
                travelSource == 2 ? large : string.Empty
            );
            SelectRecord(unit);
            RenderSection("Artwork");

            const string prefix = "ArticleImageTemplate-State-In-transit-+-injured-+-captured-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage background = images.Single(image => image.name == prefix + "Background");
            RawImage entity = images.Single(image => image.name == prefix + "Entity");
            RawImage injury = images.Single(image => image.name == prefix + "Overlay-0");
            RawImage capture = images.Single(image => image.name == prefix + "Overlay-1");
            Assert.AreSame(assets.GetTexture(sharedTravel), background.texture);
            if (travelSource > 0)
            {
                RawImage transit = images.Single(image => image.name == prefix + "Transit");
                Assert.AreSame(
                    assets.GetTexture(travelSource == 1 ? compact : large),
                    transit.texture
                );
                Assert.Less(
                    background.transform.GetSiblingIndex(),
                    transit.transform.GetSiblingIndex()
                );
                Assert.Less(
                    transit.transform.GetSiblingIndex(),
                    entity.transform.GetSiblingIndex()
                );
            }
            else
                Assert.IsFalse(images.Any(image => image.name == prefix + "Transit"));
            Assert.AreSame(assets.GetTexture(compact), entity.texture);
            Assert.AreSame(
                assets.GetTexture(unit.GetField("InjuredImagePath").Value),
                injury.texture
            );
            Assert.AreSame(
                assets.GetTexture(unit.GetField("CapturedOverlayImagePath").Value),
                capture.texture
            );
            Assert.Less(background.transform.GetSiblingIndex(), entity.transform.GetSiblingIndex());
            Assert.Less(entity.transform.GetSiblingIndex(), injury.transform.GetSiblingIndex());
            Assert.Less(injury.transform.GetSiblingIndex(), capture.transform.GetSiblingIndex());
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Travel + injured")
            );
        }

        [TestCase("In-transit", true)]
        [TestCase("In-transit", false)]
        [TestCase("In-transit-+-injured-+-captured", true)]
        [TestCase("In-transit-+-injured-+-captured", false)]
        public void Render_OfficerCompactTravelFallback_FitsSquareArtworkInTheTravelLayer(
            string state,
            bool showBackground
        )
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            string sharedTravel = SetOfficerSharedTravelBackground();
            string large = unit.GetField("DisplayImagePath").Value;
            project.SetField(unit.GetField("InTransitSmallImagePath"), string.Empty);
            project.SetField(unit.GetField("InTransitImagePath"), large);
            SelectRecord(unit);
            RenderSection("Artwork");
            if (!showBackground)
                view.GetComponentsInChildren<UICheckboxView>()
                    .Single(toggle => toggle.name == "GameplayStatesBackgroundToggle")
                    .GetComponent<Toggle>()
                    .isOn = false;

            string prefix = "ArticleImageTemplate-State-" + state + "-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage frame = images.Single(image => image.name == prefix + "Backing");
            RawImage transit = images.Single(image => image.name == prefix + "Transit");
            RawImage entity = images.Single(image => image.name == prefix + "Entity");
            RectInt frameBounds = UILayout.GetSourceRect(frame.rectTransform);
            RectInt transitBounds = UILayout.GetSourceRect(transit.rectTransform);

            Assert.AreSame(assets.GetTexture(large), transit.texture);
            Assert.AreEqual(new Rect(0, 0, 1, 1), transit.uvRect);
            Assert.AreEqual(transitBounds.height, transitBounds.width);
            Assert.Less(transitBounds.width, frameBounds.width);
            Assert.AreEqual(frameBounds.height, transitBounds.height);
            Assert.That(transitBounds.center.x, Is.EqualTo(frameBounds.center.x).Within(0.5f));
            Assert.That(transitBounds.center.y, Is.EqualTo(frameBounds.center.y).Within(0.5f));
            Assert.Less(transit.transform.GetSiblingIndex(), entity.transform.GetSiblingIndex());
            if (showBackground)
            {
                RawImage background = images.Single(image => image.name == prefix + "Background");
                Assert.AreSame(assets.GetTexture(sharedTravel), background.texture);
                Assert.AreEqual(new Rect(0, 0, 1, 1), background.uvRect);
                Assert.AreEqual(frameBounds, UILayout.GetSourceRect(background.rectTransform));
                Assert.Less(
                    background.transform.GetSiblingIndex(),
                    transit.transform.GetSiblingIndex()
                );
            }
            else
                Assert.IsFalse(images.Any(image => image.name == prefix + "Background"));
        }

        [Test]
        public void Render_OfficerTravelImageReplaced_PreservesAuthoredForegroundOrder()
        {
            ContentPackEditorRecord unit = GetArtworkUnit("Officer");
            ContentPackEditorField travel = unit.GetField("InTransitSmallImagePath");
            project.SetField(travel, unit.GetField("DisplayImagePath").Value);
            project.SetFieldValues(
                unit.GetField("ArtworkLayerOrder"),
                new[] { "Entity", "Travel", "Damage", "Captured" }
            );
            SelectRecord(unit);
            RenderSection("Artwork");
            project.SetField(travel, unit.GetField("SmallDisplayImagePath").Value);
            RenderForm();

            const string prefix = "ArticleImageTemplate-State-In-transit-";
            RawImage[] images = view.GetComponentsInChildren<RawImage>();
            RawImage transit = images.Single(image => image.name == prefix + "Transit");
            RawImage portrait = images.Single(image => image.name == prefix + "Entity");
            Assert.Greater(
                transit.transform.GetSiblingIndex(),
                portrait.transform.GetSiblingIndex()
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_OfficerTravelArtwork_ShowsEditableCompactAndLargeBackgrounds(
            bool compactArtworkAssigned
        )
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer" && record.Catalog.Faction == "Alliance");
            string compactAddress = unit.GetField("SmallDisplayImagePath").Value;
            string largeAddress = unit.GetField("DisplayImagePath").Value;
            project.SetField(
                unit.GetField("InTransitSmallImagePath"),
                compactArtworkAssigned ? compactAddress : string.Empty
            );
            project.SetField(unit.GetField("InTransitImagePath"), largeAddress);
            SelectRecord(unit);
            RenderSection("Artwork");

            AssertStateActionAligned("In-transit", "InTransitSmallImagePath");
            Assert.AreSame(
                assets.GetTexture(compactArtworkAssigned ? compactAddress : largeAddress),
                view.GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "ArticleImageTemplate-State-In-transit-Transit")
                    .texture
            );

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize1")
                .onClick.Invoke();

            AssertStateActionAligned("In-transit", "InTransitImagePath");
            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        field.Field.MemberName is "InjuredImagePath" or "CapturedOverlayImagePath"
                    )
            );
            Assert.AreSame(
                assets.GetTexture(largeAddress),
                view.GetComponentsInChildren<RawImage>()
                    .Single(image =>
                        image.name == "ArticleImageTemplate-State-In-transit-Background"
                    )
                    .texture
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_EncyclopediaPreview_UsesTheEffectiveTopicBackground(bool useOverride)
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "CapitalShip" && record.ID == "CSAL001");
            string defaultAddress = ship.GetField("DisplayImagePath").Value;
            string overrideAddress = ship.GetField("SmallDisplayImagePath").Value;
            SetFactionArtworkBackground("CapitalShipBackgroundImagePath", defaultAddress);
            project.SetField(
                ship.GetField("BackgroundImagePath"),
                useOverride ? overrideAddress : string.Empty
            );
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                new XElement(
                    "StrategyWindows",
                    new XElement(
                        "Encyclopedia",
                        new XElement(
                            "FacilityButton",
                            new XElement(
                                "UpImagePath",
                                "Pack/Factions/Alliance/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-facility-button-up"
                            )
                        )
                    )
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Encyclopedia");

            EncyclopediaWindowView detailWindow =
                view.GetComponentsInChildren<EncyclopediaWindowView>()
                    .Single(window =>
                        window.name
                        == ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName
                    );
            RawImage background = detailWindow
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "DetailCardBackgroundImage");
            Texture2D expected = assets.GetTexture(useOverride ? overrideAddress : defaultAddress);
            Assert.IsNotNull(expected);
            Assert.AreSame(expected, background.texture);
        }

        [Test]
        public void Render_FactionArtwork_PreviewableFieldsHaveMatchingPreviewTargets()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            List<string> gaps = new();

            for (int index = 0; index < view.ArtworkViewOptions.Count; index++)
            {
                string category = view.ArtworkViewOptions[index];
                SelectArtworkSurface(category);
                ContentPackEditorField[] represented =
                    view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                        .SelectMany(target => target.Fields)
                        .ToArray();
                string[] missing = view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(field => field.Field)
                    .Where(field => ContentEditorContentSections.IsFactionInterfaceField(field))
                    .Where(field => field.MediaType == ContentPackEditorMediaType.Image)
                    .Where(field =>
                        !represented.Any(candidate =>
                            candidate.XmlElement == field.XmlElement
                            && candidate.XmlAttributeName == field.XmlAttributeName
                        )
                    )
                    .Select(field => field.Name)
                    .ToArray();
                if (missing.Length > 0)
                {
                    string targets = string.Join(
                        "; ",
                        view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                            .Select(target =>
                                target.name
                                + "="
                                + string.Join("|", target.Fields.Select(field => field.Name))
                            )
                    );
                    gaps.Add(
                        category
                            + ": "
                            + string.Join(", ", missing)
                            + Environment.NewLine
                            + "Targets: "
                            + targets
                    );
                }
            }

            Assert.IsEmpty(gaps, string.Join(Environment.NewLine, gaps));
        }

        [Test]
        public void Render_FleetArtworkEveryTarget_DoubleClickOpensItsExactField()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<ColorScheme><ActiveWindowTitleColorHex>B2342D</ActiveWindowTitleColorHex></ColorScheme>"
                ),
                XElement.Parse(
                    "<WindowTitleTheme>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-detail-background</ActiveImagePath>"
                        + "</WindowTitleTheme>"
                ),
                XElement.Parse(
                    "<StrategyWindows><Fleet>"
                        + "<DetailBackgroundImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-detail-background</DetailBackgroundImagePath>"
                        + "<BannerImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-construction-large</BannerImagePath>"
                        + "<Tabs>"
                        + "<CapitalShips><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-capitalship-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-capitalship-icon</InactiveImagePath></CapitalShips>"
                        + "<Starfighters><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-starfighter-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-starfighter-icon</InactiveImagePath></Starfighters>"
                        + "<Regiments><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-regiment-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-regiment-icon</InactiveImagePath></Regiments>"
                        + "<Officers><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-officer-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-officer-icon</InactiveImagePath></Officers>"
                        + "</Tabs></Fleet></StrategyWindows>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Fleet window");
            int targetCount = view.GetComponentsInChildren<ContentEditorArtworkEditTarget>().Length;
            Action<string> openSection = RenderSection;
            view.SectionRequested += openSection;

            Assert.AreEqual(
                18,
                targetCount,
                "The Fleet preview must expose every faction-owned or faction-tinted asset."
            );
            try
            {
                for (int index = 0; index < targetCount; index++)
                {
                    RenderSection("Interfaces");
                    SelectArtworkSurface("Fleet window");
                    ContentEditorArtworkEditTarget[] targets =
                        view.GetComponentsInChildren<ContentEditorArtworkEditTarget>();
                    Assert.AreEqual(
                        targetCount,
                        targets.Length,
                        "Fleet target count changed while auditing."
                    );
                    ContentEditorArtworkEditTarget target = targets[index];
                    RawImage image = target.GetComponent<RawImage>();
                    ContentPackEditorField released = target.Field;
                    ContentEditorArtworkWindowPreview preview =
                        target.GetComponentInParent<ContentEditorArtworkWindowPreview>();
                    ContentPackEditorField opened = null;
                    Action<ContentPackEditorField> capture = field => opened = field;

                    Assert.IsNotNull(released, target.name);
                    Assert.IsNotNull(preview, target.name);
                    Assert.IsTrue(
                        image.raycastTarget,
                        target.name + " must receive real pointer input."
                    );
                    if (
                        released.MediaType == ContentPackEditorMediaType.Image
                        && !string.IsNullOrWhiteSpace(released.Value)
                    )
                    {
                        Texture2D expectedTexture = assets.GetTexture(
                            released.GetMediaAddress(released.Value)
                        );
                        Assert.IsTrue(
                            image.texture == expectedTexture
                                || image.texture?.name == expectedTexture.name + "-tinted",
                            target.name
                                + " renders "
                                + image.texture?.name
                                + " but opens "
                                + released.Name
                                + "."
                        );
                    }
                    Assert.IsTrue(
                        target.GetComponents<Selectable>().All(selectable => !selectable.enabled),
                        target.name + " must not execute copied gameplay actions."
                    );
                    target.SetHovered(true);
                    ContentPackEditorField expected = target.Field;
                    GameObject frame = target
                        .transform.Find("ContentEditorArtworkHoverFrame")
                        ?.gameObject;
                    Assert.IsNotNull(frame, target.name);
                    Assert.IsTrue(frame.activeSelf, target.name);
                    Assert.IsTrue(
                        frame.GetComponentsInChildren<Image>().All(border => !border.raycastTarget),
                        target.name
                    );
                    preview.ArtworkOpened += capture;
                    try
                    {
                        target.OnPointerClick(
                            new PointerEventData(EventSystem.current)
                            {
                                button = PointerEventData.InputButton.Left,
                                clickCount = 2,
                            }
                        );
                    }
                    finally
                    {
                        preview.ArtworkOpened -= capture;
                    }

                    Assert.AreSame(expected, opened, target.name);
                    Canvas.ForceUpdateCanvases();
                    ScrollAreaLayout fields = view.GetComponent<ScrollAreaLayout>();
                    if (expected.Group == nameof(FactionTheme.ColorScheme))
                    {
                        ContentEditorColorPickerView picker =
                            view.GetComponentsInChildren<ContentEditorColorPickerView>()
                                .SingleOrDefault(item =>
                                    item.Field.Record.Key == expected.Record.Key
                                    && item.Field.MemberName == expected.MemberName
                                );
                        Assert.IsNotNull(picker, target.name + " must reveal " + expected.Name);
                        Assert.AreEqual(
                            -((RectTransform)picker.transform).anchoredPosition.y,
                            fields.ScrollArea.ContentRoot.anchoredPosition.y,
                            0.01f,
                            target.name + " must align its color card with the viewport top."
                        );
                    }
                    else
                    {
                        ContentEditorFieldView fieldView =
                            view.GetComponentsInChildren<ContentEditorFieldView>()
                                .Single(item =>
                                    item.Field.XmlElement == expected.XmlElement
                                    && item.Field.XmlAttributeName == expected.XmlAttributeName
                                );
                        float fieldTop = ((RectTransform)fieldView.transform).anchoredPosition.y;
                        float captionTop = view.GetComponentsInChildren<TMP_Text>()
                            .Where(label =>
                                label.text == expected.Caption
                                && label.transform.parent == fields.ScrollArea.ContentRoot
                                && label.rectTransform.anchoredPosition.y >= fieldTop
                            )
                            .Min(label => label.rectTransform.anchoredPosition.y);
                        Assert.AreEqual(
                            -captionTop,
                            fields.ScrollArea.ContentRoot.anchoredPosition.y,
                            0.01f,
                            target.name + " must align its image caption with the viewport top."
                        );
                    }
                }
            }
            finally
            {
                view.SectionRequested -= openSection;
            }
        }

        [Test]
        public void Render_FleetSharedSelectionMasks_OpensFactionSelectionColor()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            XElement unitTileIcons = theme
                .Element.Element(nameof(FactionTheme.PlanetOverlayTheme))
                .Element(nameof(PlanetOverlayTheme.UnitTileIcons));
            unitTileIcons.Element(nameof(UnitTileIcons.FleetDetailSelectionImagePath)).Value =
                unitTileIcons.Element(nameof(UnitTileIcons.FleetListSelectionImagePath)).Value;
            XElement colors = theme.Element.Element(nameof(FactionTheme.ColorScheme));
            if (colors == null)
            {
                colors = new XElement(nameof(FactionTheme.ColorScheme));
                theme.Element.Add(colors);
            }
            if (colors.Element(nameof(FactionColorScheme.SelectionColorHex)) == null)
                colors.Add(new XElement(nameof(FactionColorScheme.SelectionColorHex), "B2342D"));
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Fleet window");
            FleetWindowView fleet = view.GetComponentInChildren<FleetWindowView>();
            RawImage listSelection = fleet
                .GetComponentsInChildren<FleetListRowView>()
                .Single(row => row.NameTextField.text == "First fleet")
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "SelectionImage");
            RawImage detailSelection = fleet
                .GetComponentsInChildren<StrategyUnitCardView>()
                .First(card => card.gameObject.activeSelf && card.name != "ItemTemplate")
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "SelectionImage");

            foreach (RawImage image in new[] { listSelection, detailSelection })
            {
                ContentEditorArtworkEditTarget target =
                    image.GetComponent<ContentEditorArtworkEditTarget>();
                Assert.IsNotNull(target, image.name);
                Assert.AreEqual(
                    nameof(FactionColorScheme.SelectionColorHex),
                    target.Field.MemberName,
                    image.name
                );
                Assert.AreEqual(nameof(FactionTheme.ColorScheme), target.Field.Group, image.name);
            }
        }

        [Test]
        public void Render_FactionArtworkDisabledState_ShowsDefaultAndDisabledViewsSideBySide()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<StrategyWindows><Defense><PersonnelTab>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-window-tab-personnel-active-tab</ActiveImagePath>"
                        + "<InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-tab</InactiveImagePath>"
                        + "<DisabledImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-window-tab-personnel-disabled-tab</DisabledImagePath>"
                        + "</PersonnelTab></Defense></StrategyWindows>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Defense window");
            DefenseWindowView[] windows = view.GetComponentsInChildren<DefenseWindowView>();
            RawImage personnelTab = windows
                .Select(window =>
                    window
                        .GetComponentsInChildren<RawImage>(true)
                        .Single(image => image.name == "PersonnelTabButtonImage")
                )
                .Single(image =>
                    image.GetComponent<ContentEditorArtworkEditTarget>()?.Field.MemberName
                    == "DisabledImagePath"
                );
            ContentEditorArtworkEditTarget target =
                personnelTab.GetComponent<ContentEditorArtworkEditTarget>();
            Texture disabledTexture = personnelTab.texture;

            Assert.AreEqual(2, windows.Length);
            Assert.IsFalse(
                view.GetComponentsInChildren<Button>(true)
                    .Any(button => button.name.StartsWith("ArtworkState", StringComparison.Ordinal))
            );
            Assert.IsNotNull(target);
            Assert.AreEqual("DisabledImagePath", target.Field.MemberName);
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        field.Field.XmlElement == target.Field.XmlElement
                        && field.gameObject.activeSelf
                    )
            );
            target.SetHovered(true);
            Assert.AreSame(disabledTexture, personnelTab.texture);
        }

        [TestCase("Alliance")]
        [TestCase("Empire")]
        public void Render_InstalledFactionDisabledPreviews_OnlyShowFormsWithVisibleDisabledArtwork(
            string faction
        )
        {
            project = ContentPackEditorStorage.Open(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/" + faction));
            RenderSection("Interfaces");
            ContentPackEditorRecord theme = selectedPage.RelatedRecords.Single(record =>
                record.Kind == "FactionTheme"
            );
            string[] configuredCategories = theme
                .GetFields()
                .Where(field =>
                    field.MemberName == "DisabledImagePath"
                    && ContentEditorContentSections.IsFactionInterfaceField(field)
                )
                .Select(field => ContentEditorContentSections.FactionArtworkCategory(field))
                .Distinct()
                .OrderBy(category => category, StringComparer.Ordinal)
                .ToArray();
            List<string> visibleDisabledCategories = new();

            foreach (string category in configuredCategories)
            {
                SelectArtworkSurface(category);
                ContentEditorArtworkWindowPreview disabled =
                    view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                        .Single(preview => preview.name == "ArtworkDisabledWindowPreview");
                if (!disabled.gameObject.activeInHierarchy)
                    continue;
                visibleDisabledCategories.Add(category);
                Assert.IsTrue(
                    disabled.RenderedFields.Any(field => field.MemberName == "DisabledImagePath"),
                    category
                );
                Assert.IsTrue(
                    disabled
                        .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                        .SelectMany(target => target.Fields)
                        .Any(field => field.MemberName == "DisabledImagePath"),
                    category
                );
            }

            CollectionAssert.AreEquivalent(
                new[]
                {
                    "Combat",
                    "Defense window",
                    ContentEditorContentSections.FacilitiesCategory,
                    "Messages",
                },
                configuredCategories
            );
            CollectionAssert.AreEquivalent(configuredCategories, visibleDisabledCategories);
        }

        [Test]
        public void Render_FactionArtworkDisabledStateMatchingDefault_DoesNotDuplicateTheWindow()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<StrategyWindows><Defense><PersonnelTab>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-window-tab-personnel-active-tab</ActiveImagePath>"
                        + "<InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-tab</InactiveImagePath>"
                        + "<DisabledImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-window-tab-personnel-active-tab</DisabledImagePath>"
                        + "</PersonnelTab></Defense></StrategyWindows>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Defense window");

            ContentEditorArtworkWindowPreview disabled =
                view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                    .Single(preview => preview.name == "ArtworkDisabledWindowPreview");

            Assert.IsFalse(disabled.gameObject.activeInHierarchy);
            Assert.AreEqual(1, view.GetComponentsInChildren<DefenseWindowView>().Length);
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text is "Default" or "Disabled")
            );
        }

        [Test]
        public void Render_LegacyMissionTabDisabledState_DoesNotDuplicateTheWindow()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                new XElement(
                    "StrategyWindows",
                    new XElement(
                        "Missions",
                        new XElement(
                            "AgentsTab",
                            new XElement(
                                "ActiveImagePath",
                                "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                            )
                        )
                    )
                ),
                XElement.Parse(
                    "<StrategyWindows><Missions><DecoysTab>"
                        + "<InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missions-decoys-tab</InactiveImagePath>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missions-decoys-tab-pressed</ActiveImagePath>"
                        + "</DecoysTab></Missions></StrategyWindows>"
                ),
                XElement.Parse(
                    "<PlanetWindowTheme><MissionsPane><MissionTabs><SecondaryParticipants>"
                        + "<NormalImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missionpane-secondary-participants-icon</NormalImagePath>"
                        + "<SelectedImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missionpane-secondary-participants-selected-icon</SelectedImagePath>"
                        + "<DisabledImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Missions/missionpane-secondary-participants-disabled-icon</DisabledImagePath>"
                        + "</SecondaryParticipants></MissionTabs></MissionsPane></PlanetWindowTheme>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Missions");

            ContentEditorArtworkWindowPreview disabled =
                view.GetComponentsInChildren<ContentEditorArtworkWindowPreview>(true)
                    .Single(preview => preview.name == "ArtworkDisabledWindowPreview");
            Assert.IsFalse(disabled.gameObject.activeInHierarchy);
            Assert.AreEqual(1, view.GetComponentsInChildren<MissionsWindowView>().Length);
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text is "Default" or "Disabled")
            );
        }

        [Test]
        public void Render_FactionTintedMasks_DoubleClickOpensTheDedicatedColorCard()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<ColorScheme>"
                        + "<SelectionColorHex>FF0000</SelectionColorHex>"
                        + "<ActiveWindowTitleColorHex>FF0000</ActiveWindowTitleColorHex>"
                        + "</ColorScheme>"
                ),
                XElement.Parse(
                    "<WindowTitleTheme>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-detail-background</ActiveImagePath>"
                        + "</WindowTitleTheme>"
                ),
                XElement.Parse(
                    "<StrategyWindows><Defense>"
                        + "<PersonnelTab>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-window-tab-personnel-active-tab</ActiveImagePath>"
                        + "<InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-tab</InactiveImagePath>"
                        + "</PersonnelTab>"
                        + "<SelectionImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-selection</SelectionImagePath>"
                        + "<PersonnelBackgroundImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-detail-background</PersonnelBackgroundImagePath>"
                        + "</Defense></StrategyWindows>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Defense window");

            ContentEditorArtworkEditTarget[] targets =
                view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Where(target => target.Field?.Group == nameof(FactionTheme.ColorScheme))
                    .ToArray();
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    nameof(FactionColorScheme.SelectionColorHex),
                    nameof(FactionColorScheme.ActiveWindowTitleColorHex),
                },
                targets.Select(target => target.Field.MemberName)
            );

            string requested = null;
            Action<string> openSection = value =>
            {
                requested = value;
                RenderSection(value);
            };
            view.SectionRequested += openSection;
            try
            {
                ContentEditorArtworkEditTarget title = targets.Single(target =>
                    target.Field.MemberName == nameof(FactionColorScheme.ActiveWindowTitleColorHex)
                );
                title.OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                        clickCount = 2,
                    }
                );
            }
            finally
            {
                view.SectionRequested -= openSection;
            }

            Assert.AreEqual("Colors", requested);
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorColorPickerView>()
                    .Any(picker =>
                        picker.Field.MemberName
                        == nameof(FactionColorScheme.ActiveWindowTitleColorHex)
                    )
            );
        }

        [TestCase(null, false, "")]
        [TestCase("FFFFFF", false, "FFFFFF")]
        [TestCase("#2974CF9F", false, "2974CF9F")]
        [TestCase("00FF00", true, "8A3180")]
        public void Render_FactionWindowTitleColor_ShowsTheEffectiveTint(
            string color,
            bool linked,
            string expectedHex
        )
        {
            const string address =
                "Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-detail-background";
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Element(nameof(FactionTheme.ColorScheme))?.Remove();
            theme.Element.Element(nameof(FactionTheme.WindowTitleTheme))?.Remove();
            theme.Element.Add(
                new XElement(
                    nameof(FactionTheme.WindowTitleTheme),
                    new XElement(nameof(WindowTitleTheme.ActiveImagePath), address)
                )
            );
            XElement scheme = new(
                nameof(FactionTheme.ColorScheme),
                new XElement(nameof(FactionColorScheme.PrimaryColorHex), "8A3180"),
                new XElement(nameof(FactionColorScheme.ActiveWindowTitleFollowsPrimary), linked)
            );
            if (color != null)
                scheme.Add(
                    new XElement(nameof(FactionColorScheme.ActiveWindowTitleColorHex), color)
                );
            theme.Element.Add(scheme);

            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Colors");

            ContentEditorColorPickerView picker =
                view.GetComponentsInChildren<ContentEditorColorPickerView>()
                    .Single(candidate =>
                        candidate.Field.MemberName
                        == nameof(FactionColorScheme.ActiveWindowTitleColorHex)
                    );
            TMP_InputField input = picker.GetComponentInChildren<TMP_InputField>();
            RawImage sample = picker
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "Sample");
            Assert.IsNotNull(assets.GetTexture(address));
            Assert.AreEqual(expectedHex, input.text);
            if (expectedHex.Length == 0)
            {
                Assert.AreEqual("Artwork colors", ((TMP_Text)input.placeholder).text);
                Assert.AreSame(assets.GetTexture(address), sample.texture);
                input.onEndEdit.Invoke(input.text);
                Assert.IsEmpty(picker.Field.Value);
            }
            else
            {
                Assert.IsTrue(ColorUtility.TryParseHtmlString("#" + expectedHex, out Color tint));
                Assert.AreEqual((Color32)tint, (Color32)sample.color);
                Assert.AreSame(assets.GetAlphaTintedTexture(address, Color.white), sample.texture);
            }
        }

        [TestCase(420)]
        [TestCase(1120)]
        public void Render_FactionColors_FitsEditableControlsWithinEachCard(int width)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<ColorScheme>"
                        + "<SelectionColorHex>FF0000</SelectionColorHex>"
                        + "<ActiveWindowTitleColorHex>00FF00</ActiveWindowTitleColorHex>"
                        + "</ColorScheme>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));

            RenderSection("Colors");

            ContentEditorColorPickerView[] pickers =
                view.GetComponentsInChildren<ContentEditorColorPickerView>();
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    nameof(FactionColorScheme.PrimaryColorHex),
                    nameof(FactionColorScheme.HighlightTextColorHex),
                },
                pickers.Select(picker => picker.Field.MemberName)
            );
            foreach (ContentEditorColorPickerView picker in pickers)
            {
                ContentEditorColorWheel wheel =
                    picker.GetComponentInChildren<ContentEditorColorWheel>(true);
                Assert.IsNotNull(wheel, picker.Field.MemberName);
                Assert.IsNotNull(wheel.GetComponent<RawImage>().texture, picker.Field.MemberName);
                Assert.IsNotNull(wheel.transform.Find("Selector"), picker.Field.MemberName);
                Slider[] sliders = picker.GetComponentsInChildren<Slider>(true);
                Assert.AreEqual(1, sliders.Length, picker.Field.MemberName);
                Assert.IsNotNull(
                    sliders[0].GetComponent<ContentEditorSliderCommit>(),
                    picker.Field.MemberName
                );
                foreach (
                    RectTransform control in new[]
                    {
                        (RectTransform)wheel.transform,
                        (RectTransform)sliders[0].transform,
                        (RectTransform)picker.GetComponentInChildren<TMP_InputField>().transform,
                    }
                )
                {
                    RectInt bounds = UILayout.GetSourceRect(control);
                    Rect card = ((RectTransform)picker.transform).rect;
                    Assert.That(bounds.xMax, Is.LessThanOrEqualTo(card.width));
                    Assert.That(bounds.yMax, Is.LessThanOrEqualTo(card.height));
                }
            }
        }

        [Test]
        public void Render_AfterFactionColors_HidesEveryColorPickerFromOtherSections()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<ColorScheme>"
                        + "<SelectionColorHex>FF0000</SelectionColorHex>"
                        + "<ActiveWindowTitleColorHex>00FF00</ActiveWindowTitleColorHex>"
                        + "</ColorScheme>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Colors");
            Assert.IsNotEmpty(view.GetComponentsInChildren<ContentEditorColorPickerView>());

            RenderSection("General");

            Assert.IsEmpty(view.GetComponentsInChildren<ContentEditorColorPickerView>());
        }

        [Test]
        public void Render_FactionArtworkEveryAvailableSurface_RendersWithoutPresentationErrors()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            string[] options = view.ArtworkViewOptions.ToArray();

            foreach (string option in options)
            {
                Assert.DoesNotThrow(
                    () => SelectArtworkSurface(option),
                    "Failed surface: " + option
                );
                Assert.IsFalse(
                    view.GetComponentsInChildren<TMP_Text>()
                        .Any(label =>
                            label.text
                            == "The gameplay-window preview contains an image path that could not be loaded."
                        ),
                    option
                );
            }
        }

        [Test]
        public void Render_NeutralSectorArtwork_ExposesTheNeutralDefenseIcon()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find(
                ContentEditorContentSections.NeutralThemePageKey
            );
            Assert.IsNotNull(page);
            SelectPage(page);

            RenderSection("Interfaces");
            SelectArtworkSurface("Planet sector");

            ContentEditorSectorPreview preview =
                view.GetComponentInChildren<ContentEditorSectorPreview>();
            FactionTheme neutral = ContentEditorPresentation.GetNeutralTheme(project);
            string defensePath = neutral
                .PlanetOverlayTheme
                .PlanetOverlayIcons
                .Defenses
                .NormalImagePath;
            Texture2D expected = assets.GetSmoothTexture(defensePath);
            Assert.IsNotNull(expected, defensePath);
            RawImage defense = preview
                .GetComponentsInChildren<RawImage>()
                .First(image => image.name == "DefenseImage");
            Assert.AreSame(expected, defense.texture);
            ContentEditorArtworkEditTarget target =
                defense.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.AreSame(page.Record.Element, target.Field.Record.Element);
            Assert.AreEqual(defensePath, target.Field.Value);
        }

        [Test]
        public void Render_NeutralSectorWithUprisingArtwork_HidesTheFactionOverlay()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.NeutralThemePageKey));
            FactionTheme neutral = ContentEditorPresentation.GetNeutralTheme(project);
            Assert.IsNotNull(
                assets.GetTexture(neutral.PlanetOverlayTheme.PlanetSectorUprisingImagePath)
            );

            RenderSection("Interfaces");
            SelectArtworkSurface("Planet sector");

            ContentEditorSectorPreview preview =
                view.GetComponentInChildren<ContentEditorSectorPreview>();
            Assert.IsFalse(
                preview
                    .GetComponentsInChildren<RawImage>()
                    .Any(image => image.name == "UprisingImage")
            );
        }

        [Test]
        public void Render_FactionArtwork_UsesSurfaceDropdownAndExactWindowPreviews()
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme" && record.Catalog.Faction == "Alliance"
                );
            theme.Element.Add(
                XElement.Parse(
                    "<StrategyWindows>"
                        + "<Defense><PersonnelTab>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/defense-icon</ActiveImagePath>"
                        + "<InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Defense/planetsector-planet-defense-pressed</InactiveImagePath>"
                        + "</PersonnelTab></Defense>"
                        + "<Facility><ControlTab>"
                        + "<ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Facility/facility-tab</ActiveImagePath>"
                        + "</ControlTab></Facility>"
                        + "<Fleet>"
                        + "<DetailBackgroundImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-detail-background</DetailBackgroundImagePath>"
                        + "<BannerImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleet-construction-large</BannerImagePath>"
                        + "<Tabs>"
                        + "<CapitalShips><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-capitalship-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-capitalship-icon</InactiveImagePath></CapitalShips>"
                        + "<Starfighters><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-starfighter-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-starfighter-icon</InactiveImagePath></Starfighters>"
                        + "<Regiments><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-regiment-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-regiment-icon</InactiveImagePath></Regiments>"
                        + "<Officers><ActiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-officer-selected-icon</ActiveImagePath><InactiveImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/fleetspane-officer-icon</InactiveImagePath></Officers>"
                        + "</Tabs></Fleet>"
                        + "<Encyclopedia><AllDatabasesButton>"
                        + "<UpImagePath>Pack/Shared/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-all-systems-button-up</UpImagePath>"
                        + "<DownImagePath>Pack/Shared/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-all-systems-button-pressed</DownImagePath>"
                        + "</AllDatabasesButton><FacilityButton>"
                        + "<UpImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-facility-button-up</UpImagePath>"
                        + "<DownImagePath>Pack/Factions/Alliance/Strategy/UI/Windows/Encyclopedia/encyclopedia-window-facility-button-pressed</DownImagePath>"
                        + "</FacilityButton></Encyclopedia>"
                        + "</StrategyWindows>"
                ),
                XElement.Parse(
                    "<TacticalHUDLayout>"
                        + "<ImagePath>Pack/Factions/Alliance/Strategy/UI/Hud/background</ImagePath>"
                        + "<SpeedIndicatorSourceLayout><X>167</X><Y>20</Y><Width>16</Width><Height>10</Height></SpeedIndicatorSourceLayout>"
                        + "<SpeedContextSourceLayout><X>106</X><Y>19</Y><Width>80</Width><Height>11</Height></SpeedContextSourceLayout>"
                        + "<SpeedIndicators><MediumImagePath>Pack/Factions/Alliance/Strategy/UI/Hud/speed-medium</MediumImagePath></SpeedIndicators>"
                        + "<Buttons><StrategyHudButtonTheme>"
                        + "<Action>Options</Action>"
                        + "<UpImagePath>Pack/Factions/Alliance/Strategy/UI/Hud/main-button-options-up</UpImagePath>"
                        + "<PressedImagePath>Pack/Factions/Alliance/Strategy/UI/Hud/main-button-options-pressed</PressedImagePath>"
                        + "<PressedImageLayout><X>3</X><Y>355</Y><Width>27</Width><Height>41</Height></PressedImageLayout>"
                        + "<HitArea><X>3</X><Y>355</Y><Width>35</Width><Height>37</Height></HitArea>"
                        + "</StrategyHudButtonTheme></Buttons></TacticalHUDLayout>"
                )
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));

            RenderSection("Interfaces");

            MenuDropdown artworkSurface = view.GetComponentsInChildren<MenuDropdown>()
                .Single(dropdown => dropdown.name == "ArtworkViewSelector");
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    "Planet sector",
                    "Strategy view",
                    "Defense window",
                    "Fleet window",
                    ContentEditorContentSections.FacilitiesCategory,
                },
                view.ArtworkViewOptions.ToArray()
            );
            Assert.AreEqual("Planet sector", view.ArtworkViewSelection);
            CollectionAssert.AreEqual(
                view.ArtworkViewOptions,
                artworkSurface.options.Select(option => option.text).ToArray()
            );
            Assert.IsNotNull(artworkSurface.template.GetComponent<ScrollRect>().verticalScrollbar);
            RectInt selectorRect = UILayout.GetSourceRect((RectTransform)artworkSurface.transform);
            float selectorViewportWidth = artworkSurface
                .GetComponentInParent<ScrollAreaView>()
                .ViewportWidth;
            Assert.AreEqual(
                selectorViewportWidth * 0.5f,
                selectorRect.center.x,
                1f,
                "The selected surface should be centered instead of reading like a field label."
            );
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.StartsWith("Planet sector ("))
            );
            ContentEditorSectorPreview sectorPreview =
                view.GetComponentInChildren<ContentEditorSectorPreview>();
            Assert.IsNotNull(sectorPreview);
            RectInt previewRect = UILayout.GetSourceRect((RectTransform)sectorPreview.transform);
            Assert.AreEqual(520, previewRect.width);
            Assert.Greater(previewRect.height, 700);
            FactionTheme factionTheme = ContentEditorPresentation
                .GetFactionThemes(project)
                .Single(theme => theme.Name == "Alliance")
                .Theme;
            TMP_Text planetName = sectorPreview
                .GetComponentsInChildren<TMP_Text>()
                .First(label => label.name == "PlanetNameTextField");
            Assert.AreEqual(factionTheme.GetPrimaryColor(), planetName.color);
            FactionTheme neutralTheme = ContentEditorPresentation.GetNeutralTheme(project);
            Texture2D neutralDefense = assets.GetSmoothTexture(
                neutralTheme.PlanetOverlayTheme.PlanetOverlayIcons.Defenses.NormalImagePath
            );
            Assert.IsTrue(
                sectorPreview
                    .GetComponentsInChildren<RawImage>()
                    .Any(image => image.name == "DefenseImage" && image.texture == neutralDefense)
            );
            Texture2D fleetOverlay = assets.GetSmoothTexture(
                factionTheme.PlanetOverlayTheme.PlanetOverlayIcons.Fleets.NormalImagePath
            );
            Texture2D fleetHoverOverlay = assets.GetTexture(
                factionTheme.PlanetOverlayTheme.PlanetOverlayIcons.Fleets.HoverImagePath
            );
            Assert.AreSame(
                assets.GetTexture(factionTheme.GalaxyBackground.ImagePath),
                sectorPreview.GetComponent<RawImage>().texture
            );
            Assert.IsTrue(
                sectorPreview
                    .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Any(target =>
                        target.Field?.Value == factionTheme.GalaxyBackground.DestroyedPlanetIconPath
                    ),
                "The faction theme can assign a different image without editing the shared file."
            );
            Assert.AreSame(
                fleetOverlay,
                sectorPreview
                    .GetComponentsInChildren<RawImage>()
                    .First(image => image.name == "FleetImage")
                    .texture
            );
            RawImage fleetImage = sectorPreview
                .GetComponentsInChildren<RawImage>()
                .First(image => image.name == "FleetImage");
            ContentEditorArtworkEditTarget fleetTarget =
                fleetImage.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsNotNull(fleetTarget);
            Assert.IsTrue(fleetImage.raycastTarget);
            Assert.AreEqual("NormalImagePath", fleetTarget.Field.MemberName);
            Assert.IsTrue(
                fleetTarget.Field.XmlElement.Ancestors().Any(element => element.Name == "Fleets")
            );
            GameObject fleetFrame = fleetTarget
                .transform.Find("ContentEditorArtworkHoverFrame")
                .gameObject;
            Assert.IsFalse(fleetFrame.activeSelf);
            PointerEventData fleetPointer = new(null) { pointerEnter = fleetImage.gameObject };
            fleetTarget.OnPointerEnter(fleetPointer);
            Assert.IsTrue(fleetFrame.activeSelf);
            Assert.AreSame(fleetHoverOverlay, fleetImage.texture);
            Assert.AreEqual("HoverImagePath", fleetTarget.Field.MemberName);
            RectInt fleetContentBounds = assets.GetTextureContentBounds(fleetHoverOverlay);
            RectTransform fleetFrameRect = (RectTransform)fleetFrame.transform;
            Assert.AreEqual(
                (float)fleetContentBounds.xMin / fleetHoverOverlay.width,
                fleetFrameRect.anchorMin.x,
                0.001f
            );
            Assert.AreEqual(
                (float)fleetContentBounds.yMin / fleetHoverOverlay.height,
                fleetFrameRect.anchorMin.y,
                0.001f
            );
            Assert.AreEqual(
                (float)fleetContentBounds.xMax / fleetHoverOverlay.width,
                fleetFrameRect.anchorMax.x,
                0.001f
            );
            Assert.AreEqual(
                (float)fleetContentBounds.yMax / fleetHoverOverlay.height,
                fleetFrameRect.anchorMax.y,
                0.001f
            );
            Assert.Less(
                (fleetFrameRect.anchorMax.x - fleetFrameRect.anchorMin.x)
                    * (fleetFrameRect.anchorMax.y - fleetFrameRect.anchorMin.y),
                1f
            );
            Assert.IsNull(fleetFrame.GetComponent<Graphic>());
            Assert.AreEqual(4, fleetFrame.GetComponentsInChildren<Image>().Length);
            Assert.IsTrue(
                fleetFrame.GetComponentsInChildren<Image>().All(image => !image.raycastTarget)
            );
            fleetTarget.OnPointerExit(new PointerEventData(null));
            Assert.IsFalse(fleetFrame.activeSelf);
            fleetTarget.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                }
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.StartsWith("ArticleImageTemplate", StringComparison.Ordinal)
                        && image.texture != null
                    )
            );
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.StartsWith("Current: ", StringComparison.Ordinal))
            );

            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        field.Field.Value.EndsWith(
                            "planet-mission-highlighted",
                            StringComparison.Ordinal
                        )
                    )
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        field.Field.Value.EndsWith(
                            "planet-garrison-highlighted",
                            StringComparison.Ordinal
                        )
                    )
            );

            string[] visibleMembers = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(field => field.Field.MemberName)
                .ToArray();
            CollectionAssert.DoesNotContain(visibleMembers, "FleetListIconImagePath");
            CollectionAssert.DoesNotContain(visibleMembers, "OfficerBackgroundImagePath");
            CollectionAssert.DoesNotContain(visibleMembers, "CapitalShipBackgroundImagePath");
            CollectionAssert.DoesNotContain(visibleMembers, "AnimationImageRoot");

            SelectArtworkSurface("Fleet window");
            ContentEditorFieldView fleetIcon =
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(field => field.Field.MemberName == "FleetListIconImagePath");
            Assert.AreEqual("Fleet list icon image (297 × 113)", fleetIcon.Field.Caption);
            Assert.IsNull(view.GetComponentInChildren<ContentEditorSectorPreview>());
            FleetWindowView fleetWindow = view.GetComponentInChildren<FleetWindowView>();
            Assert.IsNotNull(fleetWindow);
            GameObject contentEditorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            FleetWindowView[] nestedFleetWindows = contentEditorPrefab
                .GetComponentsInChildren<FleetWindowView>(true)
                .ToArray();
            Assert.AreEqual(2, nestedFleetWindows.Length);
            foreach (FleetWindowView nestedFleetWindow in nestedFleetWindows)
            {
                GameObject fleetPrefab = PrefabUtility.GetCorrespondingObjectFromOriginalSource(
                    nestedFleetWindow.gameObject
                );
                Assert.IsNotNull(fleetPrefab);
                Assert.AreEqual(
                    "Assets/Prefabs/UI/StrategyView/FleetWindow.prefab",
                    AssetDatabase.GetAssetPath(fleetPrefab)
                );
            }
            Assert.That(fleetWindow.transform.localScale.x, Is.InRange(1f, 3f));
            var fleetSurface =
                fleetWindow.GetComponentInParent<ContentEditorArtworkWindowPreview>();
            RectInt fleetSurfaceRect = UILayout.GetSourceRect(
                (RectTransform)fleetSurface.transform
            );
            Assert.LessOrEqual(
                fleetSurfaceRect.yMax,
                fleetSurface.GetComponentInParent<ScrollAreaView>().ViewportHeight + 1f
            );
            Assert.AreSame(
                assets.GetTexture(factionTheme.StrategyWindows.Fleet.DetailBackgroundImagePath),
                fleetWindow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "DetailBackgroundImage")
                    .texture
            );
            Assert.IsTrue(
                fleetWindow
                    .GetComponentsInChildren<FleetListRowView>()
                    .Any(row => row.gameObject.activeSelf && row.name != "FleetRowTemplate")
            );
            string[] expectedFleetRows = new[] { "First fleet" }
                .Concat(
                    project
                        .GetCatalogs()
                        .Where(catalog => catalog.Faction == "Alliance")
                        .SelectMany(catalog => catalog.Records)
                        .Where(record => record.Kind == "CapitalShip")
                        .OrderBy(record => record.Name, StringComparer.Ordinal)
                        .Take(2)
                        .Select(record => record.Name)
                )
                .Concat(new[] { "Fleet in transit", "Damaged fleet" })
                .ToArray();
            CollectionAssert.AreEqual(
                expectedFleetRows,
                fleetWindow
                    .GetComponentsInChildren<FleetListRowView>()
                    .Where(row => row.gameObject.activeSelf && row.name != "FleetRowTemplate")
                    .OrderBy(row => row.Index)
                    .Select(row => row.NameTextField.text)
                    .ToArray(),
                "Expanded ships must remain directly below their parent fleet instead of appearing beneath unrelated fleet rows."
            );
            Assert.IsTrue(
                fleetWindow
                    .GetComponentsInChildren<StrategyUnitCardView>()
                    .Any(card => card.gameObject.activeSelf && card.name != "ItemTemplate")
            );
            ContentEditorArtworkWindowPreview fleetPreview =
                fleetWindow.GetComponentInParent<ContentEditorArtworkWindowPreview>();
            foreach (
                (string rowName, string imageName, string memberName) in new[]
                {
                    ("Fleet in transit", "EnrouteOverlayImage", "FleetListEnrouteIconImagePath"),
                    ("Damaged fleet", "DamagedOverlayImage", "FleetListDamagedIconImagePath"),
                }
            )
            {
                FleetListRowView row = fleetWindow
                    .GetComponentsInChildren<FleetListRowView>()
                    .Single(candidate => candidate.NameTextField.text == rowName);
                RawImage stateImage = row.GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == imageName);
                ContentEditorArtworkEditTarget stateTarget =
                    stateImage.GetComponent<ContentEditorArtworkEditTarget>();
                Assert.IsNotNull(stateTarget, rowName);
                Assert.AreEqual(memberName, stateTarget.Field.MemberName, rowName);
                ContentPackEditorField opened = null;
                fleetPreview.ArtworkOpened += field => opened = field;
                stateTarget.OnPointerClick(
                    new PointerEventData(null)
                    {
                        button = PointerEventData.InputButton.Left,
                        clickCount = 2,
                    }
                );
                Assert.AreSame(stateTarget.Field, opened, rowName);
            }
            ContentPackEditorRecord previewShip = project
                .GetCatalogs()
                .Where(catalog => catalog.Faction == "Alliance")
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "CapitalShip")
                .OrderBy(record => record.Name, StringComparer.Ordinal)
                .First();
            Texture2D previewShipTexture = assets.GetTexture(
                previewShip.Element.Element("SmallDisplayImagePath").Value
            );
            Assert.AreSame(
                previewShipTexture,
                fleetWindow
                    .GetComponentsInChildren<StrategyUnitCardView>()
                    .First(card => card.gameObject.activeSelf && card.name != "ItemTemplate")
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "EntityImage")
                    .texture
            );
            RawImage detailBackgroundImage = fleetWindow
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "DetailBackgroundImage");
            ContentEditorArtworkEditTarget editTarget =
                detailBackgroundImage.GetComponent<ContentEditorArtworkEditTarget>();
            string targetNames = string.Join(
                ",",
                fleetWindow
                    .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Select(target => target.name)
            );
            Assert.IsNotNull(
                editTarget,
                $"enabled={detailBackgroundImage.enabled}; active={detailBackgroundImage.gameObject.activeInHierarchy}; binding={detailBackgroundImage.GetComponent<ContentEditorThemeTextureBinding>()?.MemberPath}; targets={targetNames}"
            );
            Assert.AreEqual("DetailBackgroundImagePath", editTarget.Field.MemberName);
            AssertArtworkTarget(
                fleetWindow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "BannerImage"),
                "BannerImagePath",
                "Fleet"
            );
            FleetListRowView firstFleetRow = fleetWindow
                .GetComponentsInChildren<FleetListRowView>()
                .Single(row => row.NameTextField.text == "First fleet");
            AssertArtworkTarget(
                firstFleetRow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "IconImage"),
                "FleetListIconImagePath",
                "UnitTileIcons"
            );
            AssertArtworkTarget(
                firstFleetRow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "SelectionImage"),
                "FleetListSelectionImagePath",
                "UnitTileIcons"
            );
            AssertArtworkTarget(
                firstFleetRow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "StarfighterBadgeImage"),
                "FleetStarfightersBadgeImagePath",
                "UnitTileIcons"
            );
            AssertArtworkTarget(
                firstFleetRow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "TroopBadgeImage"),
                "FleetTroopsBadgeImagePath",
                "UnitTileIcons"
            );
            AssertArtworkTarget(
                firstFleetRow
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "PersonnelBadgeImage"),
                "FleetPersonnelBadgeImagePath",
                "UnitTileIcons"
            );
            StrategyUnitCardView[] activeDetailCards = fleetWindow
                .GetComponentsInChildren<StrategyUnitCardView>()
                .Where(card => card.name != "ItemTemplate")
                .ToArray();
            Assert.AreEqual(2, activeDetailCards.Length);
            AssertArtworkTarget(
                activeDetailCards[0]
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "SelectionImage"),
                "FleetDetailSelectionImagePath",
                "UnitTileIcons"
            );
            AssertArtworkTarget(
                activeDetailCards[1]
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "BackgroundImage"),
                "FleetConstructionSmallImagePath",
                "UnitTileIcons"
            );
            foreach (
                (string imageName, string owner, string memberName) in new[]
                {
                    ("CapitalShipsTabButtonImage", "CapitalShips", "ActiveImagePath"),
                    ("StarfightersTabButtonImage", "Starfighters", "InactiveImagePath"),
                    ("RegimentsTabButtonImage", "Regiments", "InactiveImagePath"),
                    ("PersonnelTabButtonImage", "Officers", "InactiveImagePath"),
                }
            )
            {
                AssertArtworkTarget(
                    fleetWindow
                        .GetComponentsInChildren<RawImage>()
                        .Single(image => image.name == imageName),
                    memberName,
                    owner
                );
            }
            GameObject detailHoverFrame = editTarget
                .transform.Find("ContentEditorArtworkHoverFrame")
                .gameObject;
            Assert.IsFalse(detailHoverFrame.activeSelf);
            editTarget.SetHovered(true);
            Assert.IsTrue(detailHoverFrame.activeSelf);
            editTarget.SetHovered(false);
            Assert.IsFalse(detailHoverFrame.activeSelf);
            RawImage entityImage = fleetWindow
                .GetComponentsInChildren<StrategyUnitCardView>()
                .First(card => card.gameObject.activeSelf && card.name != "ItemTemplate")
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "EntityImage");
            ContentEditorArtworkEditTarget entityEditTarget =
                entityImage.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsTrue(
                entityEditTarget == null || entityEditTarget.Field == null,
                "Representative unit artwork belongs to the unit editor, not this faction interface surface."
            );
            ContentPackEditorField requestedAsset = null;
            view.AssetEditRequested += field => requestedAsset = field;
            RawImage starfighterTab = fleetWindow
                .GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == "StarfightersTabButtonImage");
            Assert.IsTrue(
                starfighterTab.gameObject.activeInHierarchy,
                "The rendered Starfighters tab must remain visible and directly editable."
            );
            ContentEditorArtworkEditTarget starfighterTabTarget =
                starfighterTab.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsNotNull(starfighterTabTarget);
            Assert.AreEqual("InactiveImagePath", starfighterTabTarget.Field.MemberName);
            Texture releasedTabTexture = starfighterTab.texture;
            starfighterTabTarget.SetHovered(true);
            Assert.AreEqual("InactiveImagePath", starfighterTabTarget.Field.MemberName);
            Assert.AreSame(releasedTabTexture, starfighterTab.texture);
            RawImagePressVisual tabVisual = starfighterTab.GetComponent<RawImagePressVisual>();
            PointerEventData press = new(null) { button = PointerEventData.InputButton.Left };
            tabVisual.OnPointerDown(press);
            Assert.AreNotSame(releasedTabTexture, starfighterTab.texture);
            tabVisual.OnPointerUp(press);
            Assert.AreSame(releasedTabTexture, starfighterTab.texture);
            starfighterTabTarget.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                }
            );
            Assert.IsNull(requestedAsset);
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        field.Field.XmlElement == starfighterTabTarget.Field.XmlElement
                        && field.gameObject.activeSelf
                    )
            );
            starfighterTabTarget.SetHovered(false);
            requestedAsset = null;
            entityEditTarget?.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                }
            );
            Assert.IsNull(requestedAsset);
            Assert.IsFalse(
                fleetWindow
                    .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                    .Any(target => target.transform.Find("ContentEditorAssetEditButton") != null)
            );
            SelectArtworkSurface("Encyclopedia");
            EncyclopediaWindowView encyclopediaWindow =
                view.GetComponentInChildren<EncyclopediaWindowView>();
            Assert.IsNotNull(encyclopediaWindow);
            RawImage allDatabasesTab = encyclopediaWindow
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "AllDatabasesTabButtonImage");
            Assert.IsNotNull(allDatabasesTab.texture);
            Assert.IsNotNull(allDatabasesTab.GetComponent<ContentEditorArtworkEditTarget>());
            RawImage facilitiesTab = encyclopediaWindow
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "FacilitiesTabButtonImage");
            Assert.IsNotNull(facilitiesTab.texture);
            Assert.IsNotNull(facilitiesTab.GetComponent<ContentEditorArtworkEditTarget>());
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.text
                        == "The gameplay-window preview contains an image path that could not be loaded."
                    )
            );

            SelectArtworkSurface(ContentEditorContentSections.FacilitiesCategory);
            FacilityWindowView facilityWindow = view.GetComponentInChildren<FacilityWindowView>();
            Assert.IsNotNull(facilityWindow);
            Assert.IsNull(view.GetComponentInChildren<ConstructionWindowView>());
            Assert.Greater(facilityWindow.transform.localScale.x, 1f);

            SelectArtworkSurface("Strategy view");
            StrategyHudView strategyHud = view.GetComponentInChildren<StrategyHudView>();
            Assert.IsNotNull(strategyHud);
            RectTransform strategySurface = (RectTransform)strategyHud.transform.parent;
            RectInt strategySourceRect = UILayout.GetSourceRect(strategySurface);
            Assert.AreEqual(853, strategySourceRect.width);
            Assert.AreEqual(480, strategySourceRect.height);
            ContentEditorArtworkWindowPreview strategyPreview =
                view.GetComponentInChildren<ContentEditorArtworkWindowPreview>();
            Assert.IsNotNull(strategyPreview.GetComponent<RectMask2D>());
            float fittedScale = strategySurface.localScale.x;
            RectTransform viewportTransform = (RectTransform)strategyPreview.transform;
            Vector2 center = RectTransformUtility.WorldToScreenPoint(
                null,
                viewportTransform.TransformPoint(viewportTransform.rect.center)
            );
            strategyPreview.OnScroll(
                new PointerEventData(null) { position = center, scrollDelta = Vector2.up }
            );
            Assert.That(strategySurface.localScale.x, Is.EqualTo(fittedScale).Within(0.001f));
            Assert.IsFalse(project.IsDirty);
            RectTransform speedImage = strategyHud
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "SpeedIndicatorImage")
                .rectTransform;
            Vector2 speedPosition = speedImage.anchoredPosition;
            Vector2 speedCenter = RectTransformUtility.WorldToScreenPoint(
                null,
                speedImage.TransformPoint(speedImage.rect.center)
            );
            PointerEventData placement = new(null)
            {
                button = PointerEventData.InputButton.Left,
                pressPosition = speedCenter,
                position = speedCenter + new Vector2(10, 5),
            };
            Vector2 fittedPosition = strategySurface.anchoredPosition;
            strategyPreview.OnBeginDrag(placement);
            strategyPreview.OnDrag(placement);
            Assert.Greater(speedImage.anchoredPosition.x, speedPosition.x);
            Assert.AreEqual(fittedPosition, strategySurface.anchoredPosition);
            placement.position = speedCenter;
            strategyPreview.OnEndDrag(placement);
            string[] opaqueMissingImages = strategyPreview
                .GetComponentsInChildren<RawImage>()
                .Where(image => image.enabled && image.texture == null && image.color.a > 0.01f)
                .Select(image => image.name)
                .ToArray();
            Assert.IsEmpty(
                opaqueMissingImages,
                "The complete Strategy view cannot contain opaque graphics without artwork: "
                    + string.Join(", ", opaqueMissingImages)
            );
            Assert.LessOrEqual(
                UILayout.GetSourceRect((RectTransform)strategyPreview.transform).yMax,
                strategyPreview.GetComponentInParent<ScrollAreaView>().ViewportHeight + 1f
            );
            RawImage optionsButton = strategyHud
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "OptionsButtonImage");
            ContentEditorArtworkEditTarget optionsTarget =
                optionsButton.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsNotNull(optionsTarget);
            Assert.IsTrue(optionsTarget.CanMove);
            Assert.IsTrue(optionsButton.raycastTarget);
            Assert.AreEqual("UpImagePath", optionsTarget.Field.MemberName);
            Texture optionsUp = optionsButton.texture;
            optionsTarget.SetHovered(true);
            Assert.AreEqual("PressedImagePath", optionsTarget.Field.MemberName);
            Assert.AreNotSame(optionsUp, optionsButton.texture);
            requestedAsset = null;
            optionsTarget.OnPointerClick(
                new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                }
            );
            Assert.IsNull(requestedAsset);
            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field =>
                        field.Field.XmlElement == optionsTarget.Field.XmlElement
                        && field.gameObject.activeSelf
                    )
            );
            optionsTarget.SetHovered(false);
            RawImage galaxyBackground = strategyPreview
                .GetComponentInChildren<GalaxyMapView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "BackgroundImage");
            GalaxyMapView galaxyMap = strategyPreview.GetComponentInChildren<GalaxyMapView>();
            ContentPackEditorRecord[] expectedSectors = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "PlanetSector")
                .ToArray();
            Assert.AreEqual(
                expectedSectors.Length,
                galaxyMap.GetComponentsInChildren<PlanetSectorClusterView>().Length
            );
            Assert.AreEqual(
                expectedSectors.Sum(sector => sector.Planets.Count),
                galaxyMap
                    .GetComponentsInChildren<RawImage>()
                    .Count(image =>
                        image.name.StartsWith("Star", StringComparison.Ordinal)
                        && image.name.EndsWith("Image", StringComparison.Ordinal)
                        && image.name != "StarImageTemplate"
                    )
            );
            Texture2D mixedMarker = assets.GetTexture(
                factionTheme.GalaxyBackground.PlanetIcons.Mixed
            );
            Assert.IsFalse(
                galaxyMap
                    .GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.StartsWith("Star", StringComparison.Ordinal)
                        && image.texture == mixedMarker
                    ),
                "The removed mixed marker must not be synthesized into the full-galaxy preview."
            );
            Texture2D destroyedPlanetTexture = assets.GetTexture(
                factionTheme.GalaxyBackground.DestroyedPlanetIconPath
            );
            Assert.IsFalse(
                galaxyMap
                    .GetComponentsInChildren<RawImage>()
                    .Any(image =>
                        image.name.StartsWith("Star", StringComparison.Ordinal)
                        && image.texture == destroyedPlanetTexture
                    ),
                "Destroyed-planet artwork belongs to the sector window and must not obscure the galaxy map."
            );
            Assert.AreSame(
                assets.GetTexture(factionTheme.GalaxyBackground.ImagePath),
                galaxyBackground.texture
            );
            Assert.IsNotNull(
                galaxyBackground.GetComponent<ContentEditorArtworkEditTarget>(),
                "The faction theme owns its galaxy background assignment."
            );
            RectInt galaxyRect = UILayout.GetSourceRect(galaxyBackground.rectTransform);
            Assert.GreaterOrEqual(galaxyRect.xMin, strategySourceRect.xMin);
            Assert.GreaterOrEqual(galaxyRect.yMin, strategySourceRect.yMin);
            Assert.LessOrEqual(galaxyRect.xMax, strategySourceRect.xMax);
            Assert.LessOrEqual(galaxyRect.yMax, strategySourceRect.yMax);
            RawImage speedIndicator = strategyPreview
                .GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == "SpeedIndicatorImage");
            Assert.IsTrue(speedIndicator.gameObject.activeInHierarchy);
            Assert.IsTrue(speedIndicator.enabled);
            Assert.IsNotNull(speedIndicator.texture);
            ContentEditorArtworkEditTarget speedTarget =
                speedIndicator.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsNotNull(speedTarget);
            Assert.IsTrue(speedTarget.CanMove);
            RectTransform speedInteraction = strategyPreview
                .GetComponentsInChildren<RectTransform>(true)
                .Single(rect => rect.name == "GameSpeedButton");
            Assert.IsTrue(speedInteraction.gameObject.activeInHierarchy);
            Canvas.ForceUpdateCanvases();
            Vector2 speedGrabPoint = RectTransformUtility.WorldToScreenPoint(
                null,
                speedInteraction.TransformPoint(speedInteraction.rect.center)
            );
            Assert.IsFalse(
                RectTransformUtility.RectangleContainsScreenPoint(
                    speedIndicator.rectTransform,
                    speedGrabPoint,
                    null
                ),
                "The representative grab point must exercise the larger speed-control region."
            );
            Assert.IsTrue(speedTarget.ContainsScreenPoint(speedGrabPoint, null));
            Assert.IsTrue(speedTarget.BeginMove());
            IReadOnlyList<ContentEditorArtworkPlacementChange> speedChanges =
                speedTarget.CompleteMove(new Vector2Int(5, 3));
            Assert.AreEqual(4, speedChanges.Count);
            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(TacticalHUDLayout.SpeedIndicatorSourceLayout),
                    nameof(TacticalHUDLayout.SpeedContextSourceLayout),
                },
                speedChanges
                    .Select(change => change.Field.XmlElement.Parent.Name.LocalName)
                    .Distinct()
                    .ToArray()
            );

            RenderSection("Default backgrounds");
            ContentEditorFieldView[] backgroundFields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    "OfficerBackgroundImagePath",
                    "CapitalShipBackgroundImagePath",
                    "StarfighterBackgroundImagePath",
                },
                backgroundFields.Select(field => field.Field.MemberName).ToArray()
            );
            Assert.AreEqual(3, backgroundFields.Length);
            Assert.IsTrue(
                backgroundFields.All(field =>
                    field
                        .GetComponentsInChildren<Button>()
                        .Count(button => button.gameObject.activeSelf) == 1
                )
            );
            CollectionAssert.AreEquivalent(
                new[] { "Officers", "Capital ships", "Starfighters" },
                view.GetComponentsInChildren<TMP_Text>()
                    .Where(label => label.text is "Officers" or "Capital ships" or "Starfighters")
                    .Select(label => label.text)
                    .ToArray()
            );
            int[] actionTops = backgroundFields
                .Select(field => UILayout.GetSourceRect((RectTransform)field.transform).y)
                .ToArray();
            Assert.IsTrue(actionTops.All(top => top == actionTops[0]));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_FactionArtworkTransparentOverlay_ShowsVisiblePixelsInsteadOfTransparentCanvas()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(1200, 900);
            Canvas.ForceUpdateCanvases();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));

            RenderSection("Interfaces");

            const string address =
                "Pack/Factions/Alliance/Strategy/UI/Windows/Fleet/planet-fleet-normal";
            Texture2D texture = assets.GetTexture(address);
            RectInt contentBounds = assets.GetTextureContentBounds(texture);
            RawImage preview = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.StartsWith("ArticleImageTemplate", StringComparison.Ordinal)
                    && image.texture == texture
                );
            Rect expectedUv = new Rect(
                (float)contentBounds.x / texture.width,
                (float)contentBounds.y / texture.height,
                (float)contentBounds.width / texture.width,
                (float)contentBounds.height / texture.height
            );
            RectInt previewBounds = UILayout.GetSourceRect(preview.rectTransform);

            Assert.Less(contentBounds.width * contentBounds.height, texture.width * texture.height);
            Assert.AreEqual(expectedUv, preview.uvRect);
            Assert.AreEqual(
                (float)contentBounds.width / contentBounds.height,
                (float)previewBounds.width / previewBounds.height,
                0.01f
            );
            Assert.IsFalse(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.StartsWith("Current: ", StringComparison.Ordinal))
            );
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("Officers", "Encyclopedia", 1000)]
        [TestCase("Officers", "Encyclopedia", 1800)]
        [TestCase("Capital ships", "Encyclopedia", 1000)]
        public void Render_MediaTabAfterGeneral_KeepsTheImageAboveEveryField(
            string category,
            string tabName,
            int width
        )
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentPackEditorRecord record = project
                .GetCatalogs()
                .First(catalog => catalog.Name == category)
                .Records.First();
            SelectRecord(record);
            RenderSection(tabName);
            Canvas.ForceUpdateCanvases();
            RawImage image = view.GetComponentsInChildren<RawImage>()
                .Single(control => control.name == "ArticleImageTemplate-Unit-preview-Entity");
            RectTransform content = (RectTransform)image.transform.parent;
            Bounds imageBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                content,
                image.transform
            );
            foreach (
                ContentEditorFieldView field in view.GetComponentsInChildren<ContentEditorFieldView>()
            )
            {
                Bounds fieldBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                    content,
                    field.transform
                );
                Assert.LessOrEqual(fieldBounds.max.y, imageBounds.min.y - 8, field.name);
            }
            ContentPackEditorField art = ContentEditorContentSections
                .EncyclopediaFields(record, project.GetCatalogs())
                .First(field => field.MediaType == ContentPackEditorMediaType.Image);
            Assert.AreSame(assets.GetTexture(art.Value), image.texture);
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase("Skills")]
        [TestCase("Probability")]
        [TestCase("Ranges")]
        public void Render_InheritedCompactRows_KeepsSuccessiveFieldControlsSeparated(string area)
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            if (area == "Skills")
                SelectRecord(
                    project
                        .GetCatalogs()
                        .SelectMany(catalog => catalog.Records)
                        .First(record => record.Kind == "Officer")
                );
            else if (area == "Probability")
                SelectSharedMissionRules();
            else
            {
                SelectRecord(
                    project
                        .GetCatalogs()
                        .SelectMany(catalog => catalog.Records)
                        .First(record => record.Kind == "GameGenerationConfig")
                );
                RenderSection("Support");
            }
            Canvas.ForceUpdateCanvases();
            ContentEditorFieldView[] fields =
                view.GetComponentsInChildren<ContentEditorFieldView>();
            Assert.IsTrue(fields.Any(field => field.Field.CanInherit));
            for (int first = 0; first < fields.Length; first++)
            for (int second = first + 1; second < fields.Length; second++)
                Assert.IsFalse(
                    FieldRect(fields[first]).Overlaps(FieldRect(fields[second])),
                    fields[first].name + " overlaps " + fields[second].name
                );
        }

        /// <summary>
        /// Chooses a representative unit and gives shared facilities an explicit preview faction.
        /// </summary>
        /// <param name="kind">The unit kind to represent.</param>
        /// <returns>The editable unit with a known faction theme.</returns>
        private ContentPackEditorRecord GetArtworkUnit(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record =>
                    record.Kind == kind
                    && (kind == "Building" || record.Catalog.Faction == "Alliance")
                    && !ContentEditorUnitArtworkLayout.IsHeadquartersIcon(record)
                );
            if (kind == "Building")
                unit.Element.SetElementValue("ManufacturingFactionInstanceIDs", "FNALL1");
            return unit;
        }

        /// <summary>
        /// Configures the shared officer travel background independently of per-unit artwork.
        /// </summary>
        /// <returns>The shared travel background's content address.</returns>
        private string SetOfficerSharedTravelBackground()
        {
            FactionTheme source = SetGameplayWindowBackgrounds();
            string address = source.StrategyWindows.Fleet.PersonnelEnrouteBackgroundImagePath;
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            theme
                .Element.Element("StrategyWindows")
                .Element("Fleet")
                .Add(new XElement("PersonnelEnrouteBackgroundImagePath", address));
            return address;
        }

        /// <summary>
        /// Supplies the shipped gameplay-window backgrounds independently of encyclopedia artwork.
        /// </summary>
        /// <returns>The shipped faction theme supplying the expected gameplay assets.</returns>
        private FactionTheme SetGameplayWindowBackgrounds()
        {
            FactionTheme source = TestContent.Data.FactionThemes.Single(theme =>
                theme.FactionInstanceID == "FNALL1"
            );
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            theme.Element.Element("StrategyWindows")?.Remove();
            theme.Element.Add(
                new XElement(
                    "StrategyWindows",
                    new XElement(
                        "Fleet",
                        new XElement(
                            "DetailBackgroundImagePath",
                            source.StrategyWindows.Fleet.DetailBackgroundImagePath
                        )
                    ),
                    new XElement(
                        "Status",
                        new XElement(
                            "BackgroundImagePath",
                            source.StrategyWindows.Status.BackgroundImagePath
                        )
                    ),
                    new XElement(
                        "BattleAlert",
                        new XElement(
                            "ResultListBackgroundImagePath",
                            source.StrategyWindows.BattleAlert.ResultListBackgroundImagePath
                        ),
                        new XElement(
                            "SummaryBackgroundImagePath",
                            source.StrategyWindows.BattleAlert.SummaryBackgroundImagePath
                        )
                    )
                )
            );
            return source;
        }

        /// <summary>
        /// Sets one faction-level unit artwork background through the projected theme fields.
        /// </summary>
        /// <param name="memberName">The artwork-default member to update.</param>
        /// <param name="address">The content address to assign.</param>
        private void SetFactionArtworkBackground(string memberName, string address)
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            ContentPackEditorField background = ContentEditorContentSections
                .FactionArtworkFields(theme)
                .Single(field => field.MemberName == memberName);
            project.SetField(background, address);
        }

        /// <summary>
        /// Selects one faction interface preview through its authored dropdown.
        /// </summary>
        /// <param name="caption">The exact interface surface caption.</param>
        private void SelectArtworkSurface(string caption)
        {
            MenuDropdown selector = view.GetComponentsInChildren<MenuDropdown>()
                .Single(dropdown => dropdown.name == "ArtworkViewSelector");
            int index = selector.options.FindIndex(option => option.text == caption);
            Assert.GreaterOrEqual(index, 0, caption);
            selector.value = index;
            Assert.AreEqual(caption, view.ArtworkViewSelection);
            Assert.AreEqual(caption, selector.captionText.text);
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Configures the gray personnel card used by the runtime Defense and Fleet presentations.
        /// </summary>
        /// <param name="address">The content address to use for both personnel-card contexts.</param>
        private void SetFactionPersonnelBackground(string address)
        {
            ContentPackEditorRecord theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
            theme.Element.Element("StrategyWindows")?.Remove();
            theme.Element.Add(
                new XElement(
                    "StrategyWindows",
                    new XElement("Defense", new XElement("PersonnelBackgroundImagePath", address)),
                    new XElement("Fleet", new XElement("PersonnelBackgroundImagePath", address))
                )
            );
        }

        /// <summary>
        /// Verifies that a literal preview image navigates to its semantically owned theme field.
        /// </summary>
        /// <param name="image">The rendered preview image.</param>
        /// <param name="memberName">The exact serialized member expected for the image.</param>
        /// <param name="ownerName">The required serialized owner in the field path.</param>
        private static void AssertArtworkTarget(RawImage image, string memberName, string ownerName)
        {
            ContentEditorArtworkEditTarget target =
                image.GetComponent<ContentEditorArtworkEditTarget>();
            Assert.IsNotNull(target, image.name);
            Assert.IsNotNull(target.Field, image.name);
            Assert.AreEqual(memberName, target.Field.MemberName, image.name);
            Assert.IsTrue(
                target
                    .Field.XmlElement.Ancestors()
                    .Any(element => element.Name.LocalName == ownerName),
                image.name + " must belong to " + ownerName + "."
            );
        }

        /// <summary>
        /// Gets the occupied field rectangle in the shared canvas coordinates.
        /// </summary>
        /// <param name="field">The rendered field.</param>
        /// <returns>The occupied rectangle.</returns>
        private static Rect FieldRect(ContentEditorFieldView field)
        {
            Vector3[] corners = new Vector3[4];
            ((RectTransform)field.transform).GetWorldCorners(corners);
            return Rect.MinMaxRect(
                corners[0].x + .01f,
                corners[0].y + .01f,
                corners[2].x - .01f,
                corners[2].y - .01f
            );
        }

        /// <summary>
        /// Presents the strategy preview with the stock advisor artwork and placement.
        /// </summary>
        private void RenderStrategyAdvisorPreview()
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "advisor-layout"),
                "advisor-layout-test",
                "Advisor layout test",
                "1.0.0"
            );
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            RenderSection("Interfaces");
            SelectArtworkSurface("Strategy view");
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Verifies that one state action belongs to the preview it changes.
        /// </summary>
        /// <param name="state">The state-preview name.</param>
        /// <param name="memberName">The serialized image member.</param>
        private void AssertStateActionAligned(string state, string memberName)
        {
            RawImage preview = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith("State-" + state + "-Backing", StringComparison.Ordinal)
                );
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(item => item.Field.MemberName == memberName);
            RectInt previewBounds = UILayout.GetSourceRect(preview.rectTransform);
            RectInt fieldBounds = UILayout.GetSourceRect((RectTransform)field.transform);

            Assert.AreEqual(previewBounds.x, fieldBounds.x, memberName);
            Assert.AreEqual(previewBounds.width, fieldBounds.width, memberName);
            Assert.GreaterOrEqual(fieldBounds.y, previewBounds.yMax, memberName);
            Assert.AreEqual(1, field.GetComponentsInChildren<Button>().Length, memberName);
        }

        /// <summary>
        /// Opens the model settings with separate completed and construction artwork.
        /// </summary>
        private void OpenBillboards()
        {
            ContentPackEditorRecord station = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            ShipModel artwork = TestContent
                .Pack.GameData.CapitalShips.Single(ship => ship.CanDestroyPlanets)
                .Model;
            station.Element.Elements(nameof(CapitalShip.Model)).Remove();
            station.Element.Add(
                new XElement(
                    nameof(CapitalShip.Model),
                    new XElement(nameof(ShipModel.BillboardImagePath), artwork.BillboardImagePath),
                    new XElement(
                        nameof(ShipModel.ConstructionBillboardImagePath),
                        artwork.ConstructionBillboardImagePath
                    )
                )
            );

            SelectRecord(station);
            RenderSection(ContentEditorContentSections.ModelSection);
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Presents one record directly through the form's public boundary.
        /// </summary>
        /// <param name="record">The definition to display.</param>
        private void SelectRecord(ContentPackEditorRecord record)
        {
            selectedRecord = record;
            selectedPage = null;
            section = ContentPackEditorProjector
                .BuildSelection(record, null, null, "General")
                .Section;
            RenderForm();
        }

        /// <summary>
        /// Opens the main menu inspector against the current working manifest.
        /// </summary>
        private void SelectMainMenu()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorMainMenuSettings.PageKey));
        }

        /// <summary>
        /// Locates an inline image thumbnail outside the cockpit preview.
        /// </summary>
        /// <param name="id">The menu control to inspect.</param>
        /// <returns>The target bound to the control's main image.</returns>
        private ContentEditorArtworkEditTarget MenuThumbnail(string id) =>
            view.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Single(item =>
                    item.Field?.MemberName == nameof(MainMenuControlLayout.ImagePath)
                    && (string)item.Field.Container.Attribute("ID") == id
                    && item.transform.parent.name != id
                );

        /// <summary>
        /// Finds the image fields currently shown for Exit.
        /// </summary>
        /// <returns>The visible Exit artwork fields.</returns>
        private IEnumerable<ContentEditorFieldView> ExitImageFields() =>
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Where(item =>
                    item.Field?.MediaType == ContentPackEditorMediaType.Image
                    && (string)item.Field.Container.Attribute("ID") == "ExitButton"
                );

        /// <summary>
        /// Opens the Exit picker and executes one of its offered commands.
        /// </summary>
        /// <param name="choice">The caption of the command to execute.</param>
        private void ChooseExitArtwork(string choice)
        {
            ContentEditorMenuCommand[] choices = null;
            view.ArtworkMenuRequested += (_, commands) => choices = commands;
            ExitImageFields()
                .Single(item =>
                    item.Field.MemberName != nameof(MainMenuControlLayout.PressedImagePath)
                )
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "Import")
                .onClick.Invoke();
            choices.Single(command => command.Text == choice).Execute();
        }

        /// <summary>
        /// Presents a projected page without constructing navigation controls.
        /// </summary>
        /// <param name="page">The logical page to display.</param>
        private void SelectPage(ContentEditorTreeNode page)
        {
            selectedPage = page;
            selectedRecord =
                page.Record
                ?? page.Catalog?.DocumentRecord
                ?? page.Fields?.FirstOrDefault()?.Record;
            section = "General";
            RenderForm();
        }

        /// <summary>
        /// Gets the shared element picker for the current preview.
        /// </summary>
        /// <returns>The current picker.</returns>
        private TMP_Dropdown GetInterfaceElementPicker() =>
            view.GetComponentsInChildren<TMP_Dropdown>(true)
                .Single(control => control.name == "InterfaceElement");

        /// <summary>
        /// Selects an element through the same picker used by the editor.
        /// </summary>
        /// <param name="caption">The visible option caption.</param>
        private void ChooseInterfaceElement(string caption)
        {
            TMP_Dropdown picker = GetInterfaceElementPicker();
            int index = picker.options.FindIndex(option => option.text == caption);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), caption);
            picker.value = index;
        }

        /// <summary>
        /// Gives the small authoring fixture explicit message artwork for the selected faction.
        /// </summary>
        /// <param name="faction">The recipient faction.</param>
        /// <returns>The refreshed faction page.</returns>
        private ContentEditorTreeNode ConfigureMessageTheme(string faction)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/" + faction);
            ContentPackEditorRecord theme = page.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            XDocument xml = XDocument.Parse(theme.Catalog.Document.Text);
            XElement root = xml.Descendants(nameof(FactionTheme)).Single();
            XElement windows = root.Element("StrategyWindows");
            if (windows == null)
            {
                windows = new XElement("StrategyWindows");
                root.Add(windows);
            }
            windows.Add(
                new XElement(
                    "Messages",
                    new XElement(
                        "DetailImages",
                        new XElement(
                            "MessageDetailImageTheme",
                            new XElement("Key", "advice"),
                            new XElement(
                                "ImagePath",
                                "Pack/Factions/" + faction + "/Strategy/Messages/Images/advice"
                            )
                        ),
                        new XElement(
                            "MessageDetailImageTheme",
                            new XElement("Key", "ships_arrived"),
                            new XElement(
                                "ImagePath",
                                "Pack/Factions/"
                                    + faction
                                    + "/Strategy/Messages/Images/units-arrive"
                            )
                        )
                    )
                )
            );
            project.SetDocumentText(theme.Catalog.Document, xml.ToString());
            navigation.Render(project.GetCatalogs());
            return navigation.Find("factions/" + faction);
        }

        /// <summary>
        /// Adds explicit window artwork to the small editing fixture.
        /// </summary>
        /// <param name="category">The interface page under test.</param>
        /// <param name="window">The authored window-theme element.</param>
        /// <returns>The corresponding interface page with Alliance selected.</returns>
        private ContentEditorTreeNode ConfigureInterfaceWindow(string category, XElement window)
        {
            ContentEditorTreeNode faction = ConfigureMessageTheme("Alliance");
            ContentPackEditorRecord theme = faction.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            XDocument document = XDocument.Parse(theme.Catalog.Document.Text);
            XElement themeElement = document.Descendants(nameof(FactionTheme)).Single();
            XElement strategy = themeElement.Element("StrategyWindows");
            strategy.Element(window.Name)?.Remove();
            strategy.Add(window);
            project.SetDocumentText(theme.Catalog.Document, document.ToString());
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            view.SetInterfaceScope(theme.Key);
            return navigation.Find(ContentEditorContentSections.GetInterfacePageKey(category));
        }

        /// <summary>
        /// Adds a Finder frame and a map-filter icon to the same faction theme.
        /// </summary>
        /// <returns>The authored filter icon address.</returns>
        private string ConfigureGalacticInformationDisplay()
        {
            const string address =
                "Pack/Factions/Alliance/Strategy/UI/GalacticInformation/gid-loyalty";
            ContentEditorTreeNode finder = ConfigureInterfaceWindow(
                ContentEditorContentSections.FinderCategory,
                new XElement(
                    nameof(StrategyWindowsTheme.Finder),
                    new XElement(
                        nameof(FinderWindowTheme.OverlayFrameImagePath),
                        "Pack/Factions/Alliance/Strategy/Messages/Images/advice"
                    )
                )
            );
            ContentPackEditorRecord theme = finder.RelatedRecords.Single(record =>
                record.Catalog.Faction == "Alliance"
            );
            XDocument document = XDocument.Parse(theme.Catalog.Document.Text);
            XElement root = document.Descendants(nameof(FactionTheme)).Single();
            root.Element(nameof(FactionTheme.GalacticInformationDisplay))?.Remove();
            string path = Path.Combine(
                TestContent.Pack.FileResolver.PackRootPath,
                "Factions/Alliance/Strategy/UI/theme.xml"
            );
            root.Add(
                XDocument
                    .Load(path)
                    .Descendants(nameof(FactionTheme.GalacticInformationDisplay))
                    .Single()
            );
            project.SetDocumentText(theme.Catalog.Document, document.ToString());
            view.SetInterfaceScope(theme.Key);
            return address;
        }

        /// <summary>
        /// Selects one inspector section without constructing its window tabs.
        /// </summary>
        /// <param name="value">The section owned by the form.</param>
        private void RenderSection(string value)
        {
            section = value;
            RenderForm();
        }

        /// <summary>
        /// Applies a modifier operation change through the same project boundary as the workspace.
        /// </summary>
        /// <param name="record">The owning trait.</param>
        /// <param name="modifier">The selected row.</param>
        /// <param name="percentage">Whether to apply a percentage.</param>
        private void SetTraitModifierType(
            ContentPackEditorRecord record,
            XElement modifier,
            bool percentage
        )
        {
            project.SetTraitModifierType(record, modifier, percentage);
            view.Refresh();
        }

        /// <summary>
        /// Creates two distinct modifier rows for authoring and draft-retention checks.
        /// </summary>
        /// <returns>The updated trait record.</returns>
        private ContentPackEditorRecord CreateTraitWithTwoModifiers()
        {
            ContentPackEditorRecord trait = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Trait");
            string id = trait.ID;
            project.SetXml(
                ContentEditorXmlScope.Create(trait, null).Single(),
                "<Trait ID=\""
                    + id
                    + "\"><Modifiers>"
                    + "<Modifier Stat=\"Combat\" Amount=\"10\"/>"
                    + "<Modifier Stat=\"Diplomacy\" Amount=\"-5\"/>"
                    + "</Modifiers></Trait>"
            );
            return project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "Trait" && record.ID == id);
        }

        /// <summary>
        /// Creates only the authored form subtree and refreshes its current document bindings.
        /// </summary>
        private void RenderForm()
        {
            if (selectedPage != null)
            {
                ContentEditorNavigation navigation = new();
                navigation.Render(project.GetCatalogs());
                selectedPage = navigation.Find(selectedPage.Key);
                selectedRecord =
                    selectedPage.Record
                    ?? selectedPage.Catalog?.DocumentRecord
                    ?? selectedPage.Fields?.FirstOrDefault()?.Record;
            }
            else
            {
                string key = selectedRecord?.Key;
                selectedRecord = project
                    .GetCatalogs()
                    .SelectMany(catalog =>
                        catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                    )
                    .FirstOrDefault(record =>
                        key == null ? record.Kind == "Officer" : record.Key == key
                    );
            }
            view.Render(project, assets, selectedRecord, selectedPage, section, true);
        }

        /// <summary>
        /// Connects a submitted form value to its independent document owner.
        /// </summary>
        /// <param name="field">The submitted member.</param>
        /// <param name="values">The submitted scalar or collection values.</param>
        private void SubmitField(ContentPackEditorField field, IReadOnlyList<string> values)
        {
            if (field.IsList)
                project.SetFieldValues(field, values);
            else
                project.SetField(field, values.Single());
        }

        /// <summary>
        /// Opens shared detection rules through their visible navigation row.
        /// </summary>
        /// <returns>The current editable probability grid.</returns>
        private ContentEditorNumericGrid SelectSharedMissionRules()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            navigation.SetExpanded(true);
            ContentEditorTreeNode page = navigation
                .GetRows(string.Empty)
                .Single(node => node.Caption == "Shared mission rules");
            SelectPage(page);
            return new ContentEditorNumericGrid(page.Fields);
        }

        /// <summary>
        /// Finds a visible shared input by its probability-table coordinates.
        /// </summary>
        /// <param name="score">The row threshold.</param>
        /// <param name="column">The probability column.</param>
        /// <returns>The editable input.</returns>
        private TMP_InputField ProbabilityInput(int score, int column) =>
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "Probability" + column + "Score" + score + "Field")
                .GetComponentInChildren<TMP_InputField>();

        /// <summary>
        /// Reads the authored value directly from the project's current rules document.
        /// </summary>
        /// <param name="score">The success-table threshold.</param>
        /// <returns>The serialized value, or empty when no entry exists.</returns>
        private string ProbabilityValue(int score) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Rules")
                .Records.Single()
                .Element.Element("ProbabilityTables")
                .Element("Mission")
                .Element("Foil")
                .Elements("Entry")
                .SingleOrDefault(entry =>
                    entry.Element("Key").Value == score.ToString(CultureInfo.InvariantCulture)
                )
                ?.Element("Value")
                ?.Value
            ?? string.Empty;
    }
}
