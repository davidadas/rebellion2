using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentPackEditorWorkspaceControllerTests : ContentEditorViewTestBase
    {
        [Test]
        public async Task CropPublishingIconAsync_DismissedPicker_LeavesCropClosedAsync()
        {
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            TaskCompletionSource<string> selection = new();
            Task browsing = workspace.CropPublishingIconAsync(selection.Task, _ => Assert.Fail());

            Assert.That(browsing.IsCompleted, Is.False);
            selection.SetResult(null);
            await browsing;

            Assert.That(view.Publishing.ImageCrop.IsOpen, Is.False);
        }

        [Test]
        public async Task CropPublishingIconAsync_SelectedImage_SavesOnlyAfterConfirmationAsync()
        {
            string source = Path.Combine(folder, "source.png");
            Texture2D image = new(128, 64);
            try
            {
                File.WriteAllBytes(source, image.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            string remembered = null;
            TaskCompletionSource<string> selection = new();
            Task browsing = workspace.CropPublishingIconAsync(
                selection.Task,
                path => remembered = path
            );
            Assert.That(view.Publishing.ImageCrop.IsOpen, Is.False);

            selection.SetResult(source);
            await browsing;

            Assert.That(view.Publishing.ImageCrop.IsOpen, Is.True);
            Assert.That(remembered, Is.Null);
            string icon = Path.Combine(
                project.ProjectRootPath,
                ContentEditorPublishingStorage.DirectoryName,
                "icon.png"
            );
            Assert.That(File.Exists(icon), Is.False);
            view.Publishing.ImageCrop.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ApplyCrop")
                .onClick.Invoke();

            Assert.That(view.Publishing.ImageCrop.IsOpen, Is.False);
            Assert.That(view.Publishing.ReadSettings().IconPath, Is.EqualTo(icon));
            Assert.That(ContentEditorPublishingStorage.ReadIcon(icon), Is.Not.Empty);
            Assert.That(remembered, Is.EqualTo(source));
        }

        [Test]
        public void RemoveLevel_SecondShipLevel_ConfirmsAndRemovesTheSelectedLevel()
        {
            var ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter");
            XElement replacement = new(ship.Element);
            replacement.Element("Model")?.Remove();
            replacement.Add(
                XElement.Parse(
                    "<Model><LevelOfDetails><LevelOfDetail><Scene>Near</Scene></LevelOfDetail><LevelOfDetail><Scene>Far</Scene>"
                        + "<MaxScreenHeight>0.15</MaxScreenHeight></LevelOfDetail></LevelOfDetails></Model>"
                )
            );
            ship = project.SetXml(
                new ContentEditorXmlScope(ship, ship.Element, ship.Name),
                replacement.ToString()
            );
            workspace.RenderProject(project, assets);
            SelectRecord(ship);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ModelTab")
                .onClick.Invoke();
            var picker = view.GetComponentInChildren<CollectionEditorView>();
            picker.GetComponentInChildren<TMP_Dropdown>().value = 1;
            picker
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Remove level")
                .onClick.Invoke();

            var dialog = view.GetComponentInChildren<ActionDialogView>();
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("Remove LOD 1?")
            );
            Assert.That(ship.Element.Descendants("LevelOfDetail").Count(), Is.EqualTo(2));
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Remove level")
                .onClick.Invoke();
            Assert.That(
                ship.Element.Descendants("LevelOfDetail")
                    .Select(level => (string)level.Element("Scene")),
                Is.EqualTo(new[] { "Near" })
            );
        }

        [TestCase("CapitalShip", "Hardpoint", "Damage")]
        [TestCase("Starfighter", "Hardpoint", "Damage")]
        [TestCase("CapitalShip", "ShieldGenerator", "Capacity")]
        [TestCase("Starfighter", "ShieldGenerator", "Capacity")]
        [TestCase("Starfighter", "SublightEngine", "Health")]
        [TestCase("CapitalShip", "Hyperdrive", "Rating")]
        [TestCase("CapitalShip", "StarfighterBay", "Capacity")]
        [TestCase("CapitalShip", "TractorBeam", "Power")]
        public void AddShipComponent_NewShip_ExposesTheInstalledComponentsFields(
            string kind,
            string equipment,
            string member
        )
        {
            ContentPackEditorCatalog roster = project
                .GetCatalogs()
                .First(catalog => catalog.Records.Any(record => record.Kind == kind));
            var existingIDs = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Select(record => record.ID)
                .ToHashSet(StringComparer.Ordinal);
            ChooseUnitCategory(roster);
            string id = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == kind && !existingIDs.Contains(record.ID))
                .ID;
            OpenComponents();
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddShipComponent")
                .onClick.Invoke();
            view.GetComponentsInChildren<ContextMenuCommandView>()
                .Single(command =>
                    command
                        .GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text == ContentPackEditorField.FormatName(equipment))
                )
                .OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            Canvas.ForceUpdateCanvases();

            ContentPackEditorRecord edited = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == id);
            XElement component = edited.Element.Descendants(equipment).Last();
            Assert.That((string)component.Attribute("ComponentID"), Is.Not.Null.And.Not.Empty);
            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(control => control.Field)
                    .Any(field =>
                        field?.Record.ID == id
                        && field.MemberName == member
                        && field.XmlElement.Ancestors(equipment).Contains(component)
                    ),
                Is.True
            );
        }

        [Test]
        public void Components_GravityWellGenerator_CanBeInstalledAndRemoved()
        {
            ContentPackEditorCatalog roster = project
                .GetCatalogs()
                .First(catalog => catalog.Records.Any(record => record.Kind == "CapitalShip"));
            HashSet<string> existing = Ships()
                .Select(record => record.ID)
                .ToHashSet(StringComparer.Ordinal);
            ChooseUnitCategory(roster);
            string shipID = Ships().Single(ship => !existing.Contains(ship.ID)).ID;

            OpenComponents();
            ChooseCommand(ContentPackEditorField.FormatName("GravityWellGenerator"));
            Assert.That(
                Ships()
                    .Single(ship => ship.ID == shipID)
                    .Element.Descendants("GravityWellGenerator")
                    .Count(),
                Is.EqualTo(1)
            );

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "RemoveShipComponent")
                .onClick.Invoke();
            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == "Remove component"
                )
                .onClick.Invoke();
            Assert.That(
                Ships()
                    .Single(ship => ship.ID == shipID)
                    .Element.Descendants("GravityWellGenerator"),
                Is.Empty
            );

            IEnumerable<ContentPackEditorRecord> Ships() =>
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "CapitalShip");

            void ChooseCommand(string name)
            {
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "AddShipComponent")
                    .onClick.Invoke();
                view.GetComponentsInChildren<ContextMenuCommandView>()
                    .Single(command =>
                        command.GetComponentsInChildren<TMP_Text>().Any(label => label.text == name)
                    )
                    .OnPointerClick(
                        new PointerEventData(EventSystem.current)
                        {
                            button = PointerEventData.InputButton.Left,
                        }
                    );
                Canvas.ForceUpdateCanvases();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Bounds_UnsetBox_CanAddEditClearAndUndo(bool component)
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == (component ? "Starfighter" : "CapitalShip"));
            ship.Element.Elements("Model").Remove();
            ship.Element.Elements("Components").Remove();
            ship.Element.Elements("Bounds").Remove();
            XElement owner = component
                ? project.AddShipComponent(ship, "ShieldGenerator")
                : ship.Element;
            SelectRecord(ship);
            Click(component ? "ComponentsTab" : "ModelTab");
            Assert.IsNull(owner.Element("Bounds"));

            Click("AddBounds");
            Assert.That(
                (float)owner.Element("Bounds").Element("Size").Attribute("X"),
                Is.EqualTo(1f)
            );
            ContentEditorFieldView width = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field.XmlElement.Name == "Size" && row.Field.MemberName == "X");
            TMP_InputField input = width.GetComponentInChildren<TMP_InputField>();
            input.SetTextWithoutNotify("2.75");
            input.onEndEdit.Invoke(input.text);
            Assert.That(
                (float)owner.Element("Bounds").Element("Size").Attribute("X"),
                Is.EqualTo(2.75f)
            );
            Assert.That(
                (float)owner.Element("Bounds").Element("Size").Attribute("Y"),
                Is.EqualTo(1f)
            );

            Click("ClearBounds");
            Assert.IsNull(owner.Element("Bounds"));
            Assert.IsTrue(project.Undo());
            ContentPackEditorRecord restored = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == ship.Kind && record.ID == ship.ID);
            XElement restoredOwner = component
                ? restored.GetShipComponents().Single()
                : restored.Element;
            Assert.That(
                (float)restoredOwner.Element("Bounds").Element("Size").Attribute("X"),
                Is.EqualTo(2.75f)
            );

            void Click(string button) =>
                view.GetComponentsInChildren<Button>()
                    .Single(control => control.name == button)
                    .onClick.Invoke();
        }

        /// <summary>
        /// Opens the Components tab for the selected ship.
        /// </summary>
        private void OpenComponents() =>
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ComponentsTab")
                .onClick.Invoke();

        [TestCase("CapitalShip", null)]
        [TestCase("Starfighter", null)]
        [TestCase("CapitalShip", "12a8f0")]
        public void WeaponBanks_OptionalProjectileSettings_AllowEditingWithoutWritingDefaults(
            string kind,
            string existingColor
        )
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.GetShipHardpoints().Any());
            XElement bank = ship.GetShipHardpoints()
                .First()
                .Element("Banks")
                ?.Elements("Bank")
                .FirstOrDefault();
            if (bank == null)
            {
                bank = XElement.Parse(
                    "<Bank BankID='test'><WeaponType>LaserCannon</WeaponType><Projectile><Damage>2</Damage></Projectile></Bank>"
                );
                ship.GetShipHardpoints().First().SetElementValue("Banks", null);
                ship.GetShipHardpoints().First().Add(new XElement("Banks", bank));
            }
            bank.Element("Projectile")?.Elements("DeliveryMode").Remove();
            bank.Element("Projectile")?.Elements("ColorHex").Remove();
            if (existingColor != null)
            {
                if (bank.Element("Projectile") == null)
                    bank.Add(new XElement("Projectile"));
                bank.Element("Projectile").Add(new XElement("ColorHex", existingColor));
            }
            SelectRecord(ship);
            OpenComponents();

            var delivery = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "DeliveryMode");
            var options = delivery.GetComponentInChildren<TMP_Dropdown>();
            Assert.That(options.options[options.value].text, Is.EqualTo("Automatic (projectile)"));
            Assert.IsNotNull(delivery.GetComponentInChildren<HelpTooltipView>());
            Assert.IsNull(bank.Element("Projectile")?.Element("DeliveryMode"));
            options.value = options.options.FindIndex(choice => choice.text == "Hitscan");
            Assert.That(
                (string)bank.Element("Projectile").Element("DeliveryMode"),
                Is.EqualTo("Hitscan")
            );
            options.value = 0;
            Assert.IsNull(bank.Element("Projectile").Element("DeliveryMode"));

            var picker = view.GetComponentInChildren<ContentEditorColorPickerView>();
            Assert.IsNotNull(picker.GetComponentInChildren<ContentEditorColorWheel>());
            var hex = picker.GetComponentInChildren<TMP_InputField>();
            Assert.That(hex.text, Is.EqualTo(existingColor ?? string.Empty));
            Assert.IsFalse(
                picker
                    .GetComponentsInChildren<RawImage>()
                    .Single(image => image.name == "Sample")
                    .enabled
            );
            Assert.IsTrue(picker.Commit());
            Assert.That(
                (string)bank.Element("Projectile")?.Element("ColorHex"),
                Is.EqualTo(existingColor)
            );
            hex.text = existingColor == null ? "12a8f0" : "#12A8F0";
            Assert.IsTrue(picker.Commit());
            string authored = (string)bank.Element("Projectile").Element("ColorHex");
            Assert.That(authored, Is.EqualTo("#12A8F0"));
            Assert.IsTrue(ColorUtility.TryParseHtmlString(authored, out _));
            hex.text = string.Empty;
            Assert.IsTrue(picker.Commit());
            Assert.IsNull(bank.Element("Projectile").Element("ColorHex"));
        }

        [TestCase("CapitalShip", true)]
        [TestCase("Starfighter", false)]
        public void WeaponBanks_MultipleBanks_ApplyEditsToTheSelectedBank(
            string kind,
            bool startsWithBank
        )
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind && record.GetShipHardpoints().Any());
            XElement mount = ship.GetShipHardpoints().First();
            if (!startsWithBank)
                mount.Element("Banks")?.Remove();
            XElement[] originals =
                mount
                    .Element("Banks")
                    ?.Elements("Bank")
                    .Select(bank => new XElement(bank))
                    .ToArray()
                ?? Array.Empty<XElement>();
            SelectRecord(ship);
            OpenComponents();
            var form = view.GetComponentInChildren<ContentEditorFormView>();

            BankAction("Add bank").onClick.Invoke();
            Assert.That(form.ComponentSelection.BankIndex, Is.EqualTo(originals.Length));
            BankAction("Add bank").onClick.Invoke();
            Assert.That(form.ComponentSelection.BankIndex, Is.EqualTo(originals.Length + 1));
            XElement[] banks = mount.Element("Banks").Elements("Bank").ToArray();
            Assert.That(
                banks.Select(bank => (string)bank.Attribute("BankID")).Distinct().Count(),
                Is.EqualTo(banks.Length)
            );
            ContentEditorFieldView range = form.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field.MemberName == "Range");
            TMP_InputField input = range.GetComponentInChildren<TMP_InputField>();
            input.SetTextWithoutNotify("123");
            input.onEndEdit.Invoke(input.text);
            Assert.That((double)banks[^1].Element("Range"), Is.EqualTo(123));
            Assert.That((double)banks[^2].Element("Range"), Is.EqualTo(1));

            BankAction("Remove bank").onClick.Invoke();
            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Remove bank")
                .onClick.Invoke();
            Assert.That(
                mount.Element("Banks").Elements("Bank").Count(),
                Is.EqualTo(originals.Length + 1)
            );
            Assert.That(form.ComponentSelection.BankIndex, Is.EqualTo(originals.Length));
            Assert.That(originals.Zip(banks, XNode.DeepEquals).All(equal => equal), Is.True);

            Assert.That(project.Undo(), Is.True);
            ContentPackEditorRecord restored = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == kind && record.ID == ship.ID);
            Assert.That(
                (double)
                    restored
                        .GetShipHardpoints()
                        .First()
                        .Element("Banks")
                        .Elements("Bank")
                        .Last()
                        .Element("Range"),
                Is.EqualTo(123)
            );

            Button BankAction(string caption) =>
                form.GetComponentsInChildren<Button>()
                    .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == caption);
        }

        [TestCase("CapitalShip", 0)]
        [TestCase("CapitalShip", 1)]
        [TestCase("Starfighter", 0)]
        [TestCase("Starfighter", 1)]
        public void ShipTabs_ArtworkModelAndComponents_UseConsistentOrder(string kind, int mode)
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind);
            SelectRecord(ship);
            view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "EditingMode")
                .value = mode;
            Canvas.ForceUpdateCanvases();

            GameObject tabs = view.GetComponentsInChildren<RectTransform>()
                .Single(rect => rect.name == "InspectorTabs")
                .gameObject;
            string[] ordered = tabs.GetComponentsInChildren<Button>()
                .OrderByDescending(button => ((RectTransform)button.transform).anchoredPosition.y)
                .ThenBy(button => ((RectTransform)button.transform).anchoredPosition.x)
                .Select(button => button.GetComponentInChildren<TMP_Text>().text)
                .Where(text => text is "General" or "Artwork" or "Model" or "Components")
                .ToArray();
            Assert.That(ordered, Is.EqualTo(new[] { "General", "Artwork", "Model", "Components" }));
            Assert.That(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name == "AddShipComponent"),
                Is.False
            );
            OpenComponents();
            Assert.That(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name == "AddShipComponent"),
                Is.True
            );
            tabs.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "General")
                .onClick.Invoke();
            Assert.That(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name == "AddShipComponent"),
                Is.False
            );
        }

        [Test]
        public void Components_DockedLayout_ScrollsWithinAlignedPanels()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip" && record.GetShipHardpoints().Any());
            XElement firstMount = new(ship.GetShipHardpoints().First());
            ship.ShipHardpoints.ReplaceNodes(
                Enumerable
                    .Range(1, 8)
                    .Select(index =>
                    {
                        var mount = new XElement(firstMount);
                        mount.SetAttributeValue("ComponentID", $"mount-{index}");
                        return mount;
                    })
            );
            SelectRecord(ship);
            OpenComponents();
            Canvas.ForceUpdateCanvases();
            TMP_Dropdown filter = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "ComponentFilter");
            filter.value = 2;

            var form = view.GetComponentInChildren<ContentEditorFormView>();
            var fields = form.GetComponent<ScrollAreaLayout>();
            var card = form.GetComponentsInChildren<ContentEditorCardView>()
                .Single(candidate => candidate.name == "InstalledComponentsCard");
            Assert.That(card.transform.parent, Is.SameAs(fields.transform));
            Assert.IsFalse(
                card.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.StartsWith("Turbolaser"))
            );
            Vector2 position = card.RectTransform.anchoredPosition;
            fields.ScrollArea.AlignContentTop(120);
            Assert.That(card.RectTransform.anchoredPosition, Is.EqualTo(position));

            filter.value = 1;
            Assert.That(
                form.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(control => control.Field?.MemberName == "Range"),
                Is.True
            );
            fields.ScrollArea.AlignContentTop(240);
            Assert.That(fields.ScrollArea.ContentRoot.anchoredPosition.y, Is.Positive);
            var settings = form.GetComponentsInChildren<ContentEditorCardView>()
                .Single(candidate => candidate.name == "ComponentSettingsFrame");
            RectTransform listBar = (RectTransform)
                card.GetComponentInChildren<Scrollbar>().transform;
            RectTransform settingsBar = (RectTransform)
                form.GetComponentsInChildren<Scrollbar>()
                    .Single(bar => bar.transform.parent == fields.transform)
                    .transform;
            Assert.That(settingsBar.position.x, Is.EqualTo(listBar.position.x).Within(1));
            Assert.That(settingsBar.rect.width, Is.EqualTo(listBar.rect.width));
            var corners = new Vector3[4];
            settings.RectTransform.GetWorldCorners(corners);
            var track = new Vector3[4];
            settingsBar.GetWorldCorners(track);
            Assert.That(track[0].x, Is.GreaterThan(corners[0].x));
            Assert.That(track[0].y, Is.GreaterThan(corners[0].y));
            Assert.That(track[2].x, Is.LessThan(corners[2].x));
            Assert.That(track[2].y, Is.LessThan(corners[2].y));

            ContentEditorComponentRowView row =
                card.GetComponentsInChildren<ContentEditorComponentRowView>()
                    .Single(candidate => candidate.Index == 1);
            string label = row.GetComponentInChildren<TMP_Text>().text;
            Assert.That(label, Does.EndWith(" 2"));
            row.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
            Assert.That(
                fields
                    .ScrollArea.ContentRoot.GetComponentsInChildren<TMP_Text>()
                    .Select(text => text.text),
                Has.Member(label)
            );
            Assert.That(fields.ScrollArea.ContentRoot.anchoredPosition.y, Is.EqualTo(0).Within(1));
        }

        [UnityTest]
        public IEnumerator Components_UnplacedPartCanAttachAfterAddingAShipModel()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            ship.Element.Elements("Model").Remove();
            ship.Element.Elements("Components").Remove();
            SelectRecord(ship);
            OpenComponents();
            ButtonNamed("AddShipComponent").onClick.Invoke();
            view.GetComponentsInChildren<ContextMenuCommandView>()
                .Single(command =>
                    command.GetComponentInChildren<TMP_Text>().text == "Shield generator"
                )
                .OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            XElement generator = ship.GetShipComponents().Single();
            Assert.IsNull(generator.Element("ModelNodePath"));
            Assert.IsNull(generator.Element("Position"));

            var preview = view.GetComponentInChildren<ContentEditorShipModelPreview>(true);
            using (var serialized = new SerializedObject(preview))
            {
                SerializedProperty reference = serialized.FindProperty("camera");
                var original = (Camera)reference.objectReferenceValue;
                Camera camera = UnityEngine.Object.Instantiate(original, view.transform);
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                    camera.gameObject.SetActive(false);
                reference.objectReferenceValue = camera;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            ButtonNamed("ModelTab").onClick.Invoke();
            string modelPath = TestContent
                .Pack.GameData.CapitalShips.Single(unit => unit.TypeID == "CSAL009")
                .Model.ModelPath;
            project.SetField(ship.GetShipModelPath(), modelPath);
            OpenComponents();
            float deadline = Time.realtimeSinceStartup + 8;
            while (
                preview.Texture == null
                && !preview.LoadFailed
                && Time.realtimeSinceStartup < deadline
            )
                yield return null;
            Assert.That(preview.Texture, Is.Not.Null);

            TMP_Dropdown picker = view.GetComponentsInChildren<CollectionEditorView>()
                .Single(control => control.name == "ComponentAttachment")
                .GetComponentInChildren<TMP_Dropdown>();
            Assert.That(picker.options[picker.value].text, Is.EqualTo("Unplaced"));
            int root = picker.options.FindIndex(option => option.text == "Model root");
            Assert.That(root, Is.GreaterThanOrEqualTo(0));
            picker.value = root;
            Assert.That((string)generator.Element("ModelNodePath"), Is.EqualTo("."));
            Assert.That(generator.Element("Position"), Is.Not.Null);

            ButtonNamed("PlaceShipComponent").onClick.Invoke();
            Assert.That(preview.PlacingOnHull, Is.True);

            Button ButtonNamed(string name) =>
                view.GetComponentsInChildren<Button>().Single(button => button.name == name);
        }

        [Test]
        public void SelectRecord_DuplicateAuthoredTypeID_LinksToEditableSourceXml()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            XElement overlay = new XElement(
                "CapitalShips",
                new XAttribute("Inherit", true),
                new XElement(
                    "CapitalShip",
                    new XElement("TypeID", ship.ID),
                    new XElement("DisplayName", "Edited ship")
                ),
                new XElement(
                    "CapitalShip",
                    new XElement("TypeID", ship.ID),
                    new XElement("ResearchOrder", 10)
                )
            );
            Directory.CreateDirectory(Path.GetDirectoryName(ship.Catalog.Document.TargetPath));
            File.WriteAllText(ship.Catalog.Document.TargetPath, overlay.ToString());
            project = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.PackRootPath
            );
            workspace.RenderProject(project, assets);
            ContentPackEditorRecord previous = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip" && record.ID != ship.ID);
            SelectRecord(previous);
            ContentPackEditorRecord duplicate = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.ID == ship.ID);

            Assert.DoesNotThrow(() => SelectRecord(duplicate));

            Assert.IsTrue(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field => field.Field?.Record.ID == previous.ID)
            );
            Assert.IsFalse(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(field => field.Field?.Record.ID == duplicate.ID)
            );
            Assert.IsTrue(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(text =>
                        text.text.Contains("Duplicate TypeID")
                        && text.text.Contains(ship.ID)
                        && text.text.Contains(ship.Catalog.Document.Address)
                    )
            );

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();
            ContentEditorXmlView xml = view.GetComponentInChildren<ContentEditorXmlView>();
            XElement authored = XElement.Parse(xml.Text);
            XElement[] copies = authored.Elements("CapitalShip").ToArray();
            Assert.AreEqual(2, copies.Length);
            copies[0].Add(copies[1].Element("ResearchOrder"));
            copies[1].Remove();
            xml.GetComponentInChildren<TMP_InputField>().text = authored.ToString();
            xml.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ApplyXml")
                .onClick.Invoke();

            Assert.IsTrue(project.IsDirty);
            ContentPackEditorStorage.Save(project);
            Assert.DoesNotThrow(() => ContentEditorPackValidator.ValidateFields(project));
            Assert.AreEqual(
                1,
                XElement.Parse(duplicate.Catalog.Document.AuthoredText).Elements().Count()
            );
        }

        [Test]
        public async Task RenderValidationIssue_MissingFactionSetup_OpensTheFactionSetupFormAsync()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            project.AddFaction();
            ContentPackEditorStorage.Save(project);
            workspace.RenderProject(project, assets);
            ContentEditorValidationIssue issue = null;
            try
            {
                await ContentEditorPackValidator.ValidateAsync(project);
            }
            catch (InvalidDataException exception)
            {
                issue = ContentEditorValidationIssue.FromException(exception);
            }
            Assert.IsNotNull(issue);

            view.RenderValidationIssue(issue);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();

            TMP_Dropdown task = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "SetupTask");
            Assert.AreEqual("Faction setup", task.options[task.value].text);
        }

        [Test]
        public void RenderValidationErrors_StartingPlanetInAnotherFaction_OpensItsExactRow()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            ContentPackEditorDocument generation = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starting setup")
                .Document;
            XDocument xml = XDocument.Parse(generation.Text);
            xml.Descendants("StartingPlanets")
                .Last()
                .Add(new XElement("StartingPlanet", new XElement("Loyalty", 43)));
            project.SetDocumentText(generation, xml.ToString());
            ContentPackEditorStorage.Save(project);
            workspace.RenderProject(project, assets);
            using ContentPackEditorProject snapshot = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.ProjectRootPath
            );
            ContentEditorValidationIssue issue = ContentEditorPackValidator
                .GetFieldErrors(snapshot)
                .Single(item => item.Field?.MemberName == "PlanetTypeID");

            view.RenderValidationErrors(new[] { issue });
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();

            ContentEditorFieldView planet = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field?.MemberName == "PlanetTypeID");
            Assert.That(planet.Field.Container.Element("Loyalty")?.Value, Is.EqualTo("43"));
            Assert.That(
                planet
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Choose a starting planet."),
                Is.True
            );
        }

        [Test]
        public void RenderValidationIssue_SnapshotInvalidChoice_RevealsAndFocusesItsDropdown()
        {
            GameObject eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EditModeEventSystem>();
            try
            {
                ContentPackEditorRecord fighter = project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Starfighters")
                    .Records.Last();
                ContentPackEditorRecord snapshot = new ContentPackEditorRecord(
                    fighter.Catalog,
                    new XElement(fighter.Element)
                );
                ContentPackEditorField role = snapshot.GetField("Role");
                view.RenderValidationIssue(
                    new ContentEditorValidationIssue(
                        new ArgumentException("Starfighter role: Choose a listed value."),
                        role,
                        "Choose a listed value."
                    )
                );
                Button link = view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "OpenInvalidField");
                RawImage linkIcon = link.GetComponentInChildren<RawImage>(true);

                Assert.IsTrue(link.gameObject.activeSelf);
                Assert.AreEqual(new Vector2(16, 16), linkIcon.rectTransform.sizeDelta);
                Assert.AreEqual(
                    "Application/Strategy/UI/Windows/ui_strategyview_open_location_button",
                    linkIcon.GetComponent<ContentTextureBinding>().Address
                );
                link.onClick.Invoke();

                ContentEditorFieldView field =
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Single(item => item.Field?.MemberName == "Role");
                TMP_Dropdown dropdown = field.GetComponentInChildren<TMP_Dropdown>();
                Assert.AreSame(dropdown.gameObject, EventSystem.current.currentSelectedGameObject);
                Assert.IsTrue(field.HasError);
                Assert.AreEqual(
                    "Choose a listed value.",
                    field
                        .GetComponentsInChildren<TextMeshProUGUI>(true)
                        .Single(text => text.name == "Error")
                        .text
                );
                Assert.IsFalse(
                    field
                        .GetComponentsInChildren<Button>(true)
                        .Single(button => button.name == "Revert")
                        .gameObject.activeSelf
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(eventSystem);
            }
        }

        [Test]
        public void RenderStatus_AfterValidationIssue_HidesTheValidationLink()
        {
            ContentPackEditorField field = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First()
                .GetField("CurrentRank");
            view.RenderValidationIssue(
                new ContentEditorValidationIssue(
                    new ArgumentException("Officers/OFAL001/Current rank: Choose a listed value."),
                    field,
                    "Choose a listed value."
                )
            );
            Button link = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "OpenInvalidField");

            view.RenderStatus("Content pack saved.", false);

            Assert.IsFalse(link.gameObject.activeSelf);
        }

        [Test]
        public void ApplyArtworkPlacement_GalaxyBackgroundMove_ChangesBothCoordinatesAsOneEdit()
        {
            ContentPackEditorRecord theme = GetAllianceTheme();
            ContentPackEditorField[] fields = theme.GetFields().ToArray();
            ContentPackEditorField xField = GetGalaxyPositionField(fields, "X");
            ContentPackEditorField yField = GetGalaxyPositionField(fields, "Y");
            int originalX = int.Parse(xField.Value);
            int originalY = int.Parse(yField.Value);

            workspace.ApplyArtworkPlacement(
                new[]
                {
                    new ContentEditorArtworkPlacementChange(xField, originalX + 11),
                    new ContentEditorArtworkPlacementChange(yField, originalY + 7),
                }
            );

            Assert.AreEqual((originalX + 11).ToString(), xField.Value);
            Assert.AreEqual((originalY + 7).ToString(), yField.Value);
            Assert.AreEqual("Move interface artwork", project.UndoDescription);
            Assert.IsTrue(project.Undo());
            ContentPackEditorField[] restored = GetAllianceTheme().GetFields().ToArray();
            Assert.AreEqual(originalX.ToString(), GetGalaxyPositionField(restored, "X").Value);
            Assert.AreEqual(originalY.ToString(), GetGalaxyPositionField(restored, "Y").Value);
        }

        [Test]
        public void ResetSection_VisibleButton_ResetsOnlyTheCurrentSectionAndSupportsUndo()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            string inheritedName = officer.GetField("DisplayName").Value;
            project.SetField(officer.GetField("DisplayName"), "Overridden name");
            project.SetField(officer.GetField("EncyclopediaDescription"), "Overridden description");
            workspace.RenderProject(project, assets);
            SelectRecord(officer);
            Button resetSection = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ResetSection");

            Assert.AreEqual("Reset settings", resetSection.GetComponentInChildren<TMP_Text>().text);
            resetSection.onClick.Invoke();

            ContentPackEditorRecord reset = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            Assert.AreEqual(inheritedName, reset.GetField("DisplayName").Value);
            Assert.IsTrue(reset.GetField("DisplayName").IsInherited);
            Assert.AreEqual(
                "Overridden description",
                reset.GetField("EncyclopediaDescription").Value
            );
            Assert.AreEqual("Reset section to defaults", project.UndoDescription);
            Assert.IsFalse(resetSection.gameObject.activeSelf);
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(
                "Overridden name",
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Officers")
                    .Records.First()
                    .GetField("DisplayName")
                    .Value
            );
            Assert.AreEqual(
                "Overridden description",
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Officers")
                    .Records.First()
                    .GetField("EncyclopediaDescription")
                    .Value
            );
        }

        [Test]
        public void ResetSection_HighlightOverrideWithoutInheritedColorScheme_RestoresBaseAndSupportsUndo()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            ContentPackEditorRecord theme = GetAllianceTheme();
            Assert.IsNull(theme.Element.Element(nameof(FactionTheme.ColorScheme)));
            Color defaultHighlight = ContentEditorPresentation
                .GetFactionTheme(theme)
                .GetHighlightTextColor();
            ContentPackEditorField highlight = ContentEditorContentSections
                .FactionArtworkFields(theme)
                .Single(field =>
                    field.MemberName == nameof(FactionColorScheme.HighlightTextColorHex)
                );
            project.SetField(highlight, "ABCDEF");
            workspace.RenderProject(project, assets);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            view.RenderSection("Colors");
            Button reset = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ResetSection");
            Assert.AreEqual("Reset colors", reset.GetComponentInChildren<TMP_Text>().text);

            reset.onClick.Invoke();

            Assert.AreEqual(
                defaultHighlight,
                ContentEditorPresentation
                    .GetFactionTheme(GetAllianceTheme())
                    .GetHighlightTextColor()
            );
            Assert.IsFalse(reset.gameObject.activeSelf);
            Assert.IsTrue(project.Undo());
            ContentPackEditorField restored = GetAllianceTheme()
                .GetFields()
                .Single(field =>
                    field.MemberName == nameof(FactionColorScheme.HighlightTextColorHex)
                );
            Assert.AreEqual("ABCDEF", restored.Value);
        }

        [Test]
        public void SetField_LegacyPrimaryColorChanges_PreservesWhichColorsFollowIt()
        {
            ContentPackEditorRecord record = GetAllianceTheme();
            record.Element.Add(
                new XElement(
                    nameof(FactionTheme.ColorScheme),
                    new XElement(nameof(FactionColorScheme.PrimaryColorHex), "112233"),
                    new XElement(nameof(FactionColorScheme.HighlightTextColorHex), "112233"),
                    new XElement(nameof(FactionColorScheme.SelectionColorHex), "223344")
                )
            );
            ContentPackEditorField primary = ContentEditorContentSections
                .FactionColorFields(record)
                .Single(field => field.MemberName == nameof(FactionColorScheme.PrimaryColorHex));

            project.SetField(primary, "223344");
            project.SetField(primary, "334455");

            FactionTheme edited = ContentEditorPresentation.GetFactionTheme(record);
            Assert.AreEqual(
                new Color32(0x33, 0x44, 0x55, 0xff),
                (Color32)edited.GetHighlightTextColor()
            );
            Assert.AreEqual(
                new Color32(0x22, 0x33, 0x44, 0xff),
                (Color32)edited.GetSelectionColor()
            );
        }

        [Test]
        public void SetField_TurningOffPrimaryLink_KeepsTheDisplayedColor()
        {
            ContentPackEditorRecord record = GetAllianceTheme();
            record.Element.Add(
                new XElement(
                    nameof(FactionTheme.ColorScheme),
                    new XElement(nameof(FactionColorScheme.PrimaryColorHex), "112233"),
                    new XElement(nameof(FactionColorScheme.HighlightTextColorHex), "0000FF"),
                    new XElement(nameof(FactionColorScheme.HighlightTextFollowsPrimary), true)
                )
            );
            var fields = ContentEditorContentSections
                .FactionColorFields(record)
                .ToDictionary(field => field.MemberName);

            project.SetField(
                fields[nameof(FactionColorScheme.HighlightTextFollowsPrimary)],
                "false"
            );
            project.SetField(fields[nameof(FactionColorScheme.PrimaryColorHex)], "334455");

            FactionTheme edited = ContentEditorPresentation.GetFactionTheme(record);
            Assert.AreEqual(
                new Color32(0x11, 0x22, 0x33, 0xff),
                (Color32)edited.GetHighlightTextColor()
            );
        }

        [Test]
        public void SelectGenerationTask_TaskWithOverride_ShowsSectionResetImmediately()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            ContentPackEditorRecord setup = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == "GameGenerationConfig");
            ContentPackEditorField multiplier = setup
                .GetFields()
                .Single(field => field.MemberName == "CoreMineMultiplier");
            project.SetField(multiplier, "999");
            workspace.RenderProject(project, assets);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("category/Starting setup"));
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "GenerationTab2")
                .onClick.Invoke();
            Button resetSection = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ResetSection");
            Assert.IsFalse(resetSection.gameObject.activeSelf);

            TMP_Dropdown task = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "SetupTask");
            task.value = 3;

            Assert.IsTrue(resetSection.gameObject.activeSelf);
            Assert.IsTrue(resetSection.interactable);
            Assert.AreEqual(
                "Reset buildings",
                resetSection.GetComponentInChildren<TMP_Text>().text
            );
        }

        [Test]
        public void ResetSection_RemovedLookupThreshold_ShowsResetAndRestoresInheritedTables()
        {
            project = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "InheritedContent")
            );
            workspace.RenderProject(project, assets);
            ContentEditorNumericGrid grid = SelectSharedMissionRules();
            ContentPackEditorDocument document = grid.ResetFields.First().Document;
            string inherited = document.Text;
            Button removeFirstRow = view.GetComponentsInChildren<Button>()
                .First(button =>
                    button.name.StartsWith("RemoveScoreTemplate", StringComparison.Ordinal)
                );

            removeFirstRow.onClick.Invoke();

            Button resetSection = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ResetSection");
            Assert.AreNotEqual(inherited, document.Text);
            Assert.IsTrue(resetSection.gameObject.activeSelf);
            resetSection.onClick.Invoke();
            Assert.AreEqual(inherited, document.Text);
            Assert.IsFalse(resetSection.gameObject.activeSelf);
        }

        [Test]
        public void HandleKeyboardShortcut_FocusedPlanet_NudgesOnlyThatPlanetAndCanUndo()
        {
            ContentPackEditorRecord sector = project
                .GetCatalogs()
                .First(catalog => catalog.IsMap)
                .Records.First(record => record.Planets.Count >= 2);
            ContentPackEditorRecord first = sector.Planets[0];
            ContentPackEditorRecord second = sector.Planets[1];
            Vector2Int firstPosition = new(first.X, first.Y);
            Vector2Int secondPosition = new(second.X, second.Y);
            string before = sector.Catalog.Document.Text;
            SelectRecord(sector);
            ContentEditorPlanetDrag clicked =
                view.GetComponentsInChildren<ContentEditorPlanetDrag>()[0];
            EventSystem previous = EventSystem.current;
            GameObject eventRoot = new("Map selection events", typeof(EditModeEventSystem));
            EventSystem.current = eventRoot.GetComponent<EventSystem>();
            try
            {
                PointerEventData pointer = new(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                };
                ExecuteEvents.Execute(
                    clicked.gameObject,
                    pointer,
                    ExecuteEvents.pointerDownHandler
                );
                Assert.AreEqual(
                    "PlanetSelection",
                    EventSystem.current.currentSelectedGameObject?.name
                );
                Assert.IsTrue(
                    view.HandleKeyboardShortcut(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.D }
                    )
                );
                Assert.AreEqual(firstPosition + Vector2Int.right, new Vector2Int(first.X, first.Y));
                Assert.AreEqual(secondPosition, new Vector2Int(second.X, second.Y));
                Assert.IsTrue(project.Undo());
                Assert.AreEqual(before, sector.Catalog.Document.Text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(eventRoot);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [UnityTest]
        public IEnumerator ArrangeMapAsync_OverlappingPlanets_ClearsRenderedGeometryAndUndoesAsOneEdit()
        {
            ContentPackEditorCatalog catalog = project.GetCatalogs().First(item => item.IsMap);
            ContentPackEditorRecord sector = catalog.Records.First();
            foreach (ContentPackEditorRecord planet in sector.Planets)
                project.Move(planet, sector.X, sector.Y);
            workspace.RenderProject(project, assets);
            SelectRecord(sector);
            TMP_Dropdown faction = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(dropdown => dropdown.name == "PreviewFaction");
            faction.value = 1;
            string before = catalog.Document.Text;
            ContentEditorMapView map = view.GetComponentInChildren<ContentEditorMapView>();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            ContentEditorMapLayout captured = map.CreateLayout();
            Task<int> arranging = workspace.ArrangeMapAsync(captured, timeout.Token);
            while (!arranging.IsCompleted)
                yield return null;
            int moved = arranging.GetAwaiter().GetResult();
            Assert.Greater(moved, 0);
            Assert.AreEqual(1, faction.value);
            PlanetSectorWindowView window = view.GetComponentInChildren<PlanetSectorWindowView>();
            Rect bounds = window.GetPlanetAreaSourceRect();
            PlanetSectorPlanetView[] planets =
                window.GetComponentsInChildren<PlanetSectorPlanetView>();
            for (int i = 0; i < planets.Length; i++)
                foreach (Rect first in planets[i].GetLayoutSourceRects())
                {
                    Assert.GreaterOrEqual(first.xMin, bounds.xMin - 0.001f);
                    Assert.GreaterOrEqual(first.yMin, bounds.yMin - 0.001f);
                    Assert.LessOrEqual(first.xMax, bounds.xMax + 0.001f);
                    Assert.LessOrEqual(first.yMax, bounds.yMax + 0.001f);
                    for (int j = i + 1; j < planets.Length; j++)
                        foreach (Rect second in planets[j].GetLayoutSourceRects())
                            Assert.IsFalse(
                                first.Overlaps(second),
                                $"Planets {i} and {j} overlap: {first}, {second}."
                            );
                }
            Task<int> repeating = workspace.ArrangeMapAsync(map.CreateLayout(), timeout.Token);
            while (!repeating.IsCompleted)
                yield return null;
            Assert.AreEqual(0, repeating.GetAwaiter().GetResult());
            string arranged = catalog.Document.Text;
            Assert.IsTrue(project.Undo());
            Assert.AreEqual(before, catalog.Document.Text);
            Assert.IsTrue(project.Redo());
            Assert.AreEqual(arranged, catalog.Document.Text);
        }

        [UnityTest]
        public IEnumerator ArrangeMapAsync_GalaxyLayout_PreservesEachSectorsPlanetOffsets()
        {
            ContentPackEditorCatalog catalog = project.GetCatalogs().First(item => item.IsMap);
            ContentPackEditorRecord sector = catalog.Records.First();
            project.Move(sector, -200, -200);
            var offsets = catalog.Records.ToDictionary(
                record => record.Key,
                record =>
                    record.Planets.ToDictionary(
                        planet => planet.Key,
                        planet => new Vector2Int(planet.X - record.X, planet.Y - record.Y)
                    )
            );
            workspace.RenderProject(project, assets);
            SelectRecord(sector);
            Button galaxy = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Galaxy");
            galaxy.onClick.Invoke();
            ContentEditorMapView map = view.GetComponentInChildren<ContentEditorMapView>();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            Task<int> arranging = workspace.ArrangeMapAsync(map.CreateLayout(), timeout.Token);
            while (!arranging.IsCompleted)
                yield return null;
            Assert.Greater(arranging.GetAwaiter().GetResult(), 0);
            foreach (ContentPackEditorRecord record in catalog.Records)
            foreach (ContentPackEditorRecord planet in record.Planets)
                Assert.AreEqual(
                    offsets[record.Key][planet.Key],
                    new Vector2Int(planet.X - record.X, planet.Y - record.Y)
                );
        }

        [UnityTest]
        public IEnumerator ArrangeMapAsync_CancelledRequest_DoesNotEditCoordinates()
        {
            SelectRecord(project.GetCatalogs().First(catalog => catalog.IsMap).Records.First());
            ContentEditorMapLayout layout = view.GetComponentInChildren<ContentEditorMapView>()
                .CreateLayout();
            string before = string.Join("\n", project.Documents.Select(document => document.Text));
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();
            Task<int> arranging = workspace.ArrangeMapAsync(layout, cancellation.Token);
            while (!arranging.IsCompleted)
                yield return null;
            Assert.Throws<TaskCanceledException>(() => arranging.GetAwaiter().GetResult());
            Assert.AreEqual(
                before,
                string.Join("\n", project.Documents.Select(document => document.Text))
            );
        }

        /// <summary>
        /// Finds the Alliance theme in the fixture-owned project.
        /// </summary>
        /// <returns>The editable Alliance theme record.</returns>
        private ContentPackEditorRecord GetAllianceTheme()
        {
            return project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == "FactionTheme"
                    && record.Element.Element("FactionInstanceID")?.Value == "FNALL1"
                );
        }

        /// <summary>
        /// Finds one coordinate beneath the Galaxy background's source position.
        /// </summary>
        /// <param name="fields">The theme fields to search.</param>
        /// <param name="member">The X or Y coordinate member.</param>
        /// <returns>The matching authored coordinate field.</returns>
        private static ContentPackEditorField GetGalaxyPositionField(
            ContentPackEditorField[] fields,
            string member
        )
        {
            return fields.Single(field =>
                field.MemberName == member
                && field.XmlElement.Parent?.Name.LocalName == "SourcePosition"
                && field
                    .XmlElement.Ancestors()
                    .Any(element => element.Name.LocalName == "GalaxyBackground")
            );
        }
    }
}
