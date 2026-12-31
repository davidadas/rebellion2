using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentPackEditorViewTests : ContentEditorViewTestBase
    {
        [TestCase(false)]
        [TestCase(true)]
        public void RenderConnection_SavedTeamUnavailable_RequiresExplicitSwitch(bool switchTeam)
        {
            var publishing = OpenPublishingDraft();
            publishing.RenderConnection(new[] { "Other" });
            var buttons = publishing.GetComponentsInChildren<Button>(true);
            buttons.Single(button => button.name == "ReviewStep").onClick.Invoke();
            var picker = publishing
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(t => t.name == "PublishingTeam");
            if (switchTeam)
                picker.value = picker.options.FindIndex(option => option.text == "Other");
            string requested = null;
            publishing.PublishRequested += () => requested = publishing.ReadSettings().TeamName;

            buttons.Single(button => button.name == "ContinuePublishing").onClick.Invoke();

            Assert.That(requested, Is.EqualTo(switchTeam ? "Other" : null));
        }

        [Test]
        public void RenderConnection_UnavailableSavedTeam_KeepsDraftTeam()
        {
            view.Publishing.RenderConnection(new[] { "Other" });
            view.Publishing.Show(
                project,
                new ContentEditorPublishingSettings { TeamName = "Original" }
            );
            Assert.That(view.Publishing.ReadSettings().TeamName, Is.EqualTo("Original"));
        }

        [Test]
        public void RenderConnection_ExplicitChoiceSurvivesReconnect_KeepsChosenTeam()
        {
            view.Publishing.Show(
                project,
                new ContentEditorPublishingSettings { TeamName = "Original" }
            );
            view.Publishing.RenderConnection(new[] { "Original", "Other" });
            var picker = view
                .Publishing.GetComponentsInChildren<TMP_Dropdown>(true)
                .Single(t => t.name == "PublishingTeam");
            picker.value = picker.options.FindIndex(o => o.text == "Other");
            Assert.That(view.Publishing.ReadSettings().TeamName, Is.EqualTo("Other"));
            view.Publishing.RenderConnection(new[] { "Other", "Original" });
            Assert.That(view.Publishing.ReadSettings().TeamName, Is.EqualTo("Other"));
        }

        [Test]
        public void RenderProject_ProjectContainsEvents_SelectsFirstOfficer()
        {
            var catalogs = project.GetCatalogs();
            Assert.That(
                catalogs
                    .SelectMany(catalog => catalog.Records)
                    .Any(record => record.Kind == "GameEvent"),
                Is.True,
                "The fixture must contain a game event."
            );
            ContentPackEditorRecord firstOfficer = catalogs
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            TMP_Text recordName = view.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "RecordName");

            Assert.That(recordName.text, Is.EqualTo(firstOfficer.Name));
        }

        [Test]
        public void RenderProject_RegularOfficer_ShowsRecruitmentControls()
        {
            string[] labels = view.GetComponentsInChildren<TMP_Text>()
                .Select(label => label.text)
                .ToArray();
            Assert.That(labels, Does.Contain("Recruitable"));
            Assert.That(labels, Does.Contain("Recruitable by"));
        }

        [Test]
        public void RenderProject_EventOfficer_HidesRecruitmentControls()
        {
            SelectEventOfficer();

            string[] labels = view.GetComponentsInChildren<TMP_Text>()
                .Select(label => label.text)
                .ToArray();
            Assert.That(labels, Does.Not.Contain("Recruitable"));
            Assert.That(labels, Does.Not.Contain("Recruitable by"));
            Assert.That(labels, Does.Contain("Roster order"));
        }

        [Test]
        public void RenderProject_EventOfficer_RetainsSelectionAfterRefresh()
        {
            SelectEventOfficer();

            view.RenderProject(project, assets);

            TMP_Text title = view.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "RecordName");
            Assert.That(title.text, Is.EqualTo("Field agent"));
        }

        [Test]
        public void RenderProject_ImportedOfficerArtwork_KeepsInspectorScrollPosition()
        {
            var (field, _) = ShowArtworkSlot(empty: true);
            var area = view.GetComponentInChildren<ContentEditorFormView>()
                .GetComponent<ScrollAreaLayout>()
                .ScrollArea;
            area.VerticalNormalizedPosition = 0.5f;
            float offset = area.ContentRoot.anchoredPosition.y;
            Assert.That(offset, Is.Positive);

            ImportImage(field);

            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(1));
        }

        [TestCase(1, "InTransitImagePath")]
        [TestCase(2, "BattleResultInTransitImagePath")]
        public void RenderProject_ImportingTravelArtwork_KeepsTheSelectedCard(
            int size,
            string member
        )
        {
            ShowShipCard(size);
            var image = VisibleField(member);

            ImportImage(image);

            Assert.That(VisibleField(member).XmlElement, Is.SameAs(image.XmlElement));
        }

        [Test]
        public void RenderProject_ImportingFighterSprite_KeepsTheNextImportOnTheSameLevel()
        {
            ShowFighterLevels().GetComponentInChildren<TMP_Dropdown>().value = 1;
            var sprites = VisibleField("SpritePaths");
            XElement destination = null;
            view.ImportRequested += field => destination = field.XmlElement;

            ImportImage(sprites);
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field?.MemberName == "SpritePaths")
                .InvokePrimaryMediaAction();

            Assert.That(destination, Is.SameAs(sprites.XmlElement));
        }

        [Test]
        public void RenderProject_DiskReloadMovesLevelWithoutChangingCount_TargetsTheSurvivingLevel()
        {
            ShowFighterLevels().GetComponentInChildren<TMP_Dropdown>().value = 2;
            var sprites = VisibleField("SpritePaths");
            string height = sprites.Container.Element("MaxScreenHeight").Value;
            var disk = ReplaceMiddleLevel(sprites);
            ImportImage(sprites);

            ReloadFromDisk(sprites.Document, disk);

            Assert.That(
                VisibleField("SpritePaths").Container.Element("MaxScreenHeight").Value,
                Is.EqualTo(height)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_HistoryMovesFighterLevel_TargetsTheSurvivingLevel(bool redo)
        {
            var picker = ShowFighterLevels().GetComponentInChildren<TMP_Dropdown>();
            picker.value = 2;
            var sprites = VisibleField("SpritePaths");
            string height = sprites.Container.Element("MaxScreenHeight").Value;
            project.SetDocumentText(sprites.Document, ReplaceMiddleLevel(sprites).ToString());
            if (redo)
                Assert.IsTrue(project.Undo());
            workspace.RenderProject(project, assets);
            picker.value = redo ? 2 : 1;

            Assert.IsTrue(redo ? project.Redo() : project.Undo());
            workspace.RenderProject(project, assets);

            Assert.That(
                VisibleField("SpritePaths").Container.Element("MaxScreenHeight").Value,
                Is.EqualTo(height)
            );
        }

        [Test]
        public void RenderProject_DiskReloadRemovesSelectedLevel_RequiresAChoiceBeforeImporting()
        {
            var picker = ShowFighterLevels().GetComponentInChildren<TMP_Dropdown>();
            picker.value = 1;
            var sprites = VisibleField("SpritePaths");
            var disk = ReplaceMiddleLevel(sprites);
            ImportImage(sprites);

            ReloadFromDisk(sprites.Document, disk);

            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(row => row.Field?.MemberName == "SpritePaths"),
                Is.False
            );
            picker.value = 0;
            Assert.That(VisibleField("SpritePaths").Container.ElementsBeforeSelf(), Is.Empty);
        }

        [Test]
        public void RenderProject_NewLevelUsesDiscardedHeight_RequiresAChoice()
        {
            var picker = ShowFighterLevels().GetComponentInChildren<TMP_Dropdown>();
            picker.value = 2;
            var sprites = VisibleField("SpritePaths");
            var disk = XDocument.Parse(sprites.Document.Text);
            var levels = disk.Descendants("Starfighter")
                .Single(ship => ship.Element("TypeID")?.Value == sprites.Record.ID)
                .Descendants("LevelOfDetail")
                .ToArray();
            var extra = new XElement(levels[1]);
            extra.Element("MaxScreenHeight").Value = "0.003";
            levels.Last().AddAfterSelf(extra);
            project.SetField(VisibleField("MaxScreenHeight"), "0.003");
            ImportImage(sprites);

            ReloadFromDisk(sprites.Document, disk);

            Assert.That(picker.value, Is.EqualTo(-1));
        }

        [Test]
        public void RenderProject_UndoLevelHeightEdit_KeepsTheEditedLevel()
        {
            var picker = ShowFighterLevels().GetComponentInChildren<TMP_Dropdown>();
            picker.value = 2;
            project.SetField(VisibleField("MaxScreenHeight"), "0.003");

            Assert.IsTrue(project.Undo());
            workspace.RenderProject(project, assets);

            Assert.That(picker.value, Is.EqualTo(2));
        }

        [Test]
        public void RenderProject_UndoAddedLevel_RevealsTheLevelPicker()
        {
            var levels = ShowFighterLevels();
            levels
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Add level")
                .onClick.Invoke();
            var area = view.GetComponentInChildren<ContentEditorFormView>()
                .GetComponent<ScrollAreaLayout>()
                .ScrollArea;
            area.VerticalNormalizedPosition = 0;
            Assert.That(area.ContentRoot.anchoredPosition.y, Is.Positive);
            Assert.IsTrue(project.Undo());

            workspace.RenderProject(project, assets);

            var picker = view.GetComponentInChildren<CollectionEditorView>()
                .GetComponentInChildren<TMP_Dropdown>()
                .GetComponent<RectTransform>();
            var center = area.ViewportRoot.InverseTransformPoint(
                picker.TransformPoint(picker.rect.center)
            );
            Assert.That(area.ViewportRoot.rect.Contains(center), Is.True);
        }

        [Test]
        public void RenderProject_ImportingInterfaceArtwork_KeepsTheSelectedElementAndPanel()
        {
            OpenInterface("Messages");
            var elements = InterfacePicker("InterfaceElement");
            var panels = InterfacePicker("InterfacePanel");
            elements.value = elements.options.FindIndex(option => option.text == "Ships arrived");
            panels.value = panels.options.FindIndex(option => option.text == "Artwork only");
            var image = VisibleField("ImagePath");
            Assert.That(image.Container.Element("Key")?.Value, Is.EqualTo("ships_arrived"));

            ImportImage(image);

            Assert.That(panels.captionText.text, Is.EqualTo("Artwork only"));
            Assert.That(VisibleField("ImagePath").XmlElement, Is.SameAs(image.XmlElement));
        }

        [Test]
        public void RenderProject_ImportingMessageIllustration_KeepsTheFilteredMessage()
        {
            var title = ShowSecondMessage();
            MessageSearch().text = "advice";

            ImportImage(VisibleField("DisplayImagePath"));

            Assert.That(MessageSearch().text, Is.EqualTo("advice"));
            Assert.That(VisibleField("Title").XmlElement, Is.SameAs(title.XmlElement));
        }

        [Test]
        public void RenderProject_ImportingAfterValidation_PreservesFieldAlignment()
        {
            ShowSecondMessage();
            var field = VisibleField("DisplayImagePath");
            view.ShowField(field, "Choose an illustration.");
            var area = view.GetComponentInChildren<ContentEditorFormView>()
                .GetComponent<ScrollAreaLayout>()
                .ScrollArea;
            float offset = area.ContentRoot.anchoredPosition.y;
            Assert.That(offset, Is.Positive);

            ImportImage(VisibleField("DisplayImagePath"));

            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(1));
        }

        [Test]
        public void RenderProject_ImportingMessageIllustration_KeepsTheListScrollPosition()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(900, 1120);
            project.AddFactionMessage(StartingMessageTitle(0).Record, MessageType.Advice);
            workspace.RenderProject(project, assets);
            ShowSecondMessage();
            var list = view.GetComponentInChildren<ContentEditorMessageRowView>()
                .GetComponentInParent<ScrollAreaView>();
            list.VerticalNormalizedPosition = 0;
            float scroll = list.ContentRoot.anchoredPosition.y;
            Assert.That(scroll, Is.Positive);

            ImportImage(VisibleField("DisplayImagePath"));

            Assert.That(list.ContentRoot.anchoredPosition.y, Is.EqualTo(scroll).Within(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_DiskReloadDiscardsIllustration_KeepsTheMessageWhenSiblingsChange(
            bool move
        )
        {
            OpenArtworkMod();
            var title = ShowSecondMessage();
            var disk = XDocument.Parse(title.Document.Text);
            var message = disk.Descendants("Message")
                .Single(item => item.Element("Title")?.Value == title.Value);
            var first = message.ElementsBeforeSelf().First();
            first.SetElementValue("DisplayImagePath", message.Element("DisplayImagePath").Value);
            if (move)
            {
                var list = message.Parent;
                message.Remove();
                list.Add(message);
            }
            else
                first.Element("Body").Value += " Updated.";
            ImportImage(VisibleField("DisplayImagePath"));

            ReloadFromDisk(title.Document, disk);

            Assert.That(
                VisibleField("DisplayImagePath").Container.Element("Title").Value,
                Is.EqualTo(title.Value)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_DiskReloadLosesMessageIdentity_RequiresAChoice(bool duplicate)
        {
            OpenArtworkMod();
            var title = ShowSecondMessage();
            var disk = XDocument.Parse(title.Document.Text);
            var selected = disk.Descendants("Message")
                .Single(item => item.Element("Title")?.Value == title.Value);
            if (duplicate)
                selected.AddAfterSelf(new XElement(selected));
            else
                selected.Remove();
            MessageSearch().text = title.Value;
            ImportImage(VisibleField("DisplayImagePath"));

            ReloadFromDisk(title.Document, disk);

            Assert.That(view.GetComponentsInChildren<ContentEditorFieldView>(), Is.Empty);
            var row = view.GetComponentsInChildren<ContentEditorMessageRowView>().First();
            row.OnPointerDown(new PointerEventData(EventSystem.current));
            Assert.That(VisibleField("Title").Container, Is.SameAs(row.Message));
        }

        [Test]
        public void RenderProject_AnotherMessageUsesDiscardedTitle_RequiresAChoice()
        {
            OpenArtworkMod();
            var title = ShowSecondMessage();
            var disk = XDocument.Parse(title.Document.Text);
            disk.Descendants("Message").First().Element("Title").Value = "Revised advice";
            project.SetField(title, "Revised advice");
            ImportImage(VisibleField("DisplayImagePath"));

            ReloadFromDisk(title.Document, disk);

            Assert.That(view.GetComponentsInChildren<ContentEditorFieldView>(), Is.Empty);
        }

        [Test]
        public void RenderProject_IndependentlyAddedMessagesWithDefaultTitle_RequiresAChoice()
        {
            OpenArtworkMod();
            var title = project.AddFactionMessage(
                StartingMessageTitle(0).Record,
                MessageType.Advice
            );
            workspace.RenderProject(project, assets);
            view.ShowField(title, null);
            var disk = XDocument.Parse(title.Document.Text);
            disk.Descendants("Message")
                .Single(message => message.Element("Title")?.Value == title.Value)
                .Element("Body")
                .Value = "Other advice";
            ImportImage(VisibleField("OverlayImagePath"));

            ReloadFromDisk(title.Document, disk);

            Assert.That(view.GetComponentsInChildren<ContentEditorFieldView>(), Is.Empty);
        }

        [Test]
        public void RenderProject_UndoMessageImport_KeepsTheSelectedMessage()
        {
            var title = ShowSecondMessage();
            ImportImage(VisibleField("DisplayImagePath"));
            Assert.IsTrue(project.Undo());

            workspace.RenderProject(project, assets);

            Assert.That(VisibleField("Title").Value, Is.EqualTo(title.Value));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_HistoryChangesBothMessageBodies_KeepsTheSelectedMessage(bool redo)
        {
            var title = ShowSecondMessage();
            var xml = XDocument.Parse(title.Document.Text);
            var message = xml.Descendants("Message")
                .Single(item => item.Element("Title")?.Value == title.Value);
            message.Element("Body").Value += " Revised.";
            message.ElementsBeforeSelf("Message").First().Element("Body").Value += " Updated.";
            project.SetDocumentText(title.Document, xml.ToString());
            if (redo)
                Assert.IsTrue(project.Undo());
            workspace.RenderProject(project, assets);
            view.ShowField(StartingMessageTitle(1), null);

            Assert.IsTrue(redo ? project.Redo() : project.Undo());
            workspace.RenderProject(project, assets);

            Assert.That(VisibleField("Title").Value, Is.EqualTo(title.Value));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_HistoryRenamesMultipleMessages_KeepsTheIllustrationTarget(
            bool redo
        )
        {
            var title = ShowSecondMessage();
            var xml = XDocument.Parse(title.Document.Text);
            foreach (var message in xml.Descendants("Message"))
                message.Element("Title").Value += " revised";
            project.SetDocumentText(title.Document, xml.ToString());
            if (redo)
                Assert.IsTrue(project.Undo());
            workspace.RenderProject(project, assets);
            view.ShowField(StartingMessageTitle(1), null);

            Assert.IsTrue(redo ? project.Redo() : project.Undo());
            workspace.RenderProject(project, assets);

            Assert.That(
                VisibleField("DisplayImagePath").Container,
                Is.SameAs(StartingMessageTitle(1).Container)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_AmbiguousMessageHistory_RequiresAChoice(bool swapTitles)
        {
            var title = ShowSecondMessage();
            var xml = XDocument.Parse(title.Document.Text);
            var messages = xml.Descendants("Message").ToArray();
            if (swapTitles)
            {
                messages[0].Element("Title").Value = title.Value;
                messages[1].Element("Title").Value = StartingMessageTitle(0).Value;
            }
            else
                foreach (var message in messages)
                {
                    message.Element("Title").Value += " revised";
                    message.Element("Body").Value += " updated";
                }
            project.SetDocumentText(title.Document, xml.ToString());
            workspace.RenderProject(project, assets);
            view.ShowField(StartingMessageTitle(1), null);

            Assert.IsTrue(project.Undo());
            workspace.RenderProject(project, assets);
            workspace.RenderProject(project, assets);

            Assert.That(view.GetComponentsInChildren<ContentEditorFieldView>(), Is.Empty);
        }

        [Test]
        public void RenderProject_UndoMessageRename_RevealsTheSelectedMessage()
        {
            var title = ShowSecondMessage();
            project.SetField(title, "Updated advice");
            MessageSearch().text = title.Value;
            Assert.IsTrue(project.Undo());

            workspace.RenderProject(project, assets);

            Assert.That(
                view.GetComponentsInChildren<ContentEditorMessageRowView>()
                    .Select(row => row.Message),
                Does.Contain(VisibleField("Title").Container)
            );
        }

        [Test]
        public void RenderProject_UndoArtworkImport_KeepsTheLargeCard()
        {
            ShowShipCard(1);
            ImportImage(VisibleField("InTransitImagePath"));
            Assert.IsTrue(project.Undo());

            workspace.RenderProject(project, assets);

            Assert.That(VisibleField("InTransitImagePath").Record, Is.SameAs(FindTestShip()));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_DeletingOnlySearchResult_ShowsTheRemainingMessage(bool redo)
        {
            var title = StartingMessageTitle(0);
            if (redo)
            {
                project.RemoveFactionMessage(title);
                Assert.IsTrue(project.Undo());
                workspace.RenderProject(project, assets);
                title = StartingMessageTitle(0);
            }
            view.ShowField(title, null);
            MessageSearch().text = title.Value;
            if (redo)
                Assert.IsTrue(project.Redo());
            else
                project.RemoveFactionMessage(title);

            workspace.RenderProject(project, assets);

            var row = view.GetComponentsInChildren<ContentEditorMessageRowView>().Single();
            Assert.That(row.Message, Is.SameAs(VisibleField("Title").Container));
        }

        [TestCase("Messages", "Fleet icon", "MessageType", "Fleet")]
        [TestCase("Advisor", "Objective 2", "Condition", "OfficerCaptured")]
        public void RenderProject_ImportingRepeatedInterfaceArtwork_KeepsTheChosenImage(
            string category,
            string option,
            string member,
            string value
        )
        {
            OpenInterface(category);
            var elements = InterfacePicker("InterfaceElement");
            int index = elements.options.FindIndex(item =>
                item.text.StartsWith(option, StringComparison.Ordinal)
            );
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            elements.value = index;
            var image = VisibleField("ImagePath");
            Assert.That(image.Container.Element(member)?.Value, Is.EqualTo(value));

            ImportImage(image);

            Assert.That(VisibleField("ImagePath").XmlElement, Is.SameAs(image.XmlElement));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderProject_EarlierObjectiveMovesOrIsRemoved_KeepsTheChosenObjective(
            bool remove
        )
        {
            OpenInterface("Advisor");
            var elements = InterfacePicker("InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Objective 3");
            var image = VisibleField("ImagePath");
            string target = image.Container.Element("TargetInstanceID").Value;
            var document = image.Record.Catalog.Document;
            XDocument changed = XDocument.Parse(document.Text);
            var first = changed.Descendants(nameof(AdvisorObjectiveTheme)).First();
            var objectives = first.Parent;
            first.Remove();
            if (!remove)
                objectives.Add(first);
            project.SetField(image, FirstOfficer().GetField("DisplayImagePath").Value);
            project.SetDocumentText(document, changed.ToString());

            workspace.RenderProject(project, assets);

            Assert.That(
                VisibleField("ImagePath").Container.Element("TargetInstanceID")?.Value,
                Is.EqualTo(target)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_ChosenObjectiveRemovedOrAmbiguous_RequiresAChoiceBeforeImporting(
            bool duplicate
        )
        {
            OpenInterface("Advisor");
            var elements = InterfacePicker("InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == "Objective 3");
            var document = VisibleField("ImagePath").Record.Catalog.Document;
            XDocument changed = XDocument.Parse(document.Text);
            var selected = changed.Descendants(nameof(AdvisorObjectiveTheme)).ElementAt(2);
            if (duplicate)
                selected.AddAfterSelf(new XElement(selected));
            else
                selected.Remove();
            project.SetDocumentText(document, changed.ToString());

            workspace.RenderProject(project, assets);

            Assert.That(
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Any(row => row.Field?.IsMedia == true),
                Is.False
            );
            elements.value = 0;
            Assert.That(
                VisibleField("BackgroundImagePath").Container.Name.LocalName,
                Is.EqualTo("AdvisorReport")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_DiskReloadLosesMessageIconIdentity_RequiresAChoice(bool duplicate)
        {
            var picker = ReloadFleetIcon(duplicate, previewOnly: true);

            Assert.That(picker.value, Is.EqualTo(-1));
            Assert.That(picker.placeholder.isActiveAndEnabled, Is.True);
            Assert.That(view.GetComponentsInChildren<ContentEditorFieldView>(), Is.Empty);
        }

        [Test]
        public void RenderProject_NewObjectiveUsesDiscardedTarget_RequiresAChoice()
        {
            OpenInterface("Advisor");
            var picker = InterfacePicker("InterfaceElement");
            int index = picker.options.FindIndex(option => option.text == "Objective 3");
            picker.value = index;
            var document = VisibleField("ImagePath").Document;
            var disk = XDocument.Parse(document.Text);
            var draft = new XDocument(disk);
            var edited = draft.Descendants(nameof(AdvisorObjectiveTheme)).ElementAt(2);
            edited.SetElementValue(nameof(AdvisorObjectiveTheme.TargetInstanceID), "PIETT");
            disk.Descendants(nameof(AdvisorObjectiveTheme))
                .Last()
                .AddAfterSelf(new XElement(edited));
            project.SetDocumentText(document, draft.ToString());
            workspace.RenderProject(project, assets);
            picker.value = index;
            ImportImage(VisibleField("ImagePath"));

            ReloadFromDisk(document, disk);

            Assert.That(picker.value, Is.EqualTo(-1));
        }

        [Test]
        public void RenderProject_RemovedIcon_KeepsTheOtherWindowControlsAvailable()
        {
            var picker = ReloadFleetIcon(duplicate: false);
            var available = picker.options.Select(option => option.text).ToArray();

            picker.value = 0;

            CollectionAssert.AreEquivalent(picker.options.Select(option => option.text), available);
        }

        [Test]
        public void RenderProject_ChoosingLayoutAfterIconRemoval_RestoresPreviewGuides()
        {
            var picker = ReloadFleetIcon(duplicate: false);

            picker.value = picker.options.FindIndex(option =>
                option.text == "Index panel / Tabs / All tab button image"
            );

            Assert.That(
                view.GetComponentsInChildren<Toggle>()
                    .Any(toggle => toggle.name == "ShowGuides" && toggle.interactable),
                Is.True
            );
        }

        [TestCase("Window preview")]
        [TestCase("Artwork only")]
        public void RenderProject_RemovedWindowButton_RequiresAChoice(string panel)
        {
            OpenInterface("Messages");
            var picker = InterfacePicker("InterfaceElement");
            picker.value = picker.options.FindIndex(option => option.text == "Resource button");
            var panels = InterfacePicker("InterfacePanel");
            panels.value = panels.options.FindIndex(option => option.text == panel);
            var image = VisibleField("UpImagePath");
            var disk = XDocument.Parse(image.Document.Text);
            disk.Descendants("Messages").Elements("ResourceButton").Single().Remove();
            ImportImage(image);

            ReloadFromDisk(image.Document, disk);

            Assert.That(view.GetComponentsInChildren<ContentEditorFieldView>(), Is.Empty);
        }

        [Test]
        public void RenderProject_DiskReloadThenChoosingSecondDuplicate_KeepsItsUploadTarget()
        {
            var picker = ReloadFleetIcon(duplicate: true);
            picker.value = picker.options.FindLastIndex(item => item.text == "Fleet icon");

            ImportImage(VisibleField("ImagePath"));

            var selected = VisibleField("ImagePath").Container;
            Assert.That(
                selected
                    .ElementsBeforeSelf(selected.Name)
                    .Count(icon => icon.Element("MessageType")?.Value == "Fleet"),
                Is.EqualTo(1)
            );
        }

        [TestCase("Personnel icon")]
        [TestCase("Active personnel icon")]
        public void RenderProject_MapCategoriesReordered_KeepsTheChosenIcon(string caption)
        {
            OpenInterface(ContentEditorContentSections.GalacticInformationDisplayCategory);
            var scope = InterfacePicker("InterfaceScope");
            scope.value = scope.options.FindIndex(option => option.text == "Alliance");
            var elements = InterfacePicker("InterfaceElement");
            elements.value = elements.options.FindIndex(option => option.text == caption);
            var image = VisibleField("IconImagePath");
            string path = image.Value;
            var document = image.Record.Catalog.Document;
            XDocument changed = XDocument.Parse(document.Text);
            var first = changed.Descendants(nameof(GalacticInformationCategoryTheme)).First();
            var categories = first.Parent;
            first.Remove();
            categories.Add(first);
            project.SetDocumentText(document, changed.ToString());

            workspace.RenderProject(project, assets);

            Assert.That(VisibleField("IconImagePath").Value, Is.EqualTo(path));
        }

        [TestCase("publishing", "PublishingStatus")]
        [TestCase("connection", "ConnectionStatus")]
        [TestCase("creation", "Error")]
        public void RenderValidationIssue_UnlocatedError_KeepsItsOwningDialogOpen(
            string surface,
            string control
        )
        {
            var creation = view.GetComponentInChildren<ContentEditorPackDialogView>(true);
            if (surface == "publishing")
                view.Publishing.Show(project, new ContentEditorPublishingSettings());
            if (surface == "connection")
                view.Connection.Show();
            if (surface == "creation")
                creation.Show();
            var input = view
                .Connection.GetComponentsInChildren<TMP_InputField>(true)
                .FirstOrDefault();
            if (surface == "connection")
                input.text = "unsaved-token";
            view.RenderValidationIssue(
                new ContentEditorValidationIssue(
                    new InvalidDataException("Unavailable validation detail.")
                )
            );
            Button status = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == control);
            Assert.That(status.interactable, Is.False);
            Assert.That(
                status.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Unavailable validation detail.")
            );
            Assert.That(
                surface == "publishing" ? view.Publishing.IsOpen
                    : surface == "connection" ? view.Connection.IsOpen
                    : creation.IsOpen,
                Is.True
            );
            if (surface == "connection")
                Assert.That(input.text, Is.EqualTo("unsaved-token"));
        }

        [TestCase("workspace")]
        [TestCase("publishing")]
        [TestCase("connection")]
        [TestCase("creation")]
        public void RenderStatus_UnlocatedError_DisplaysTheMessageWithoutALink(string surface)
        {
            string control = "OpenInvalidField";
            if (surface == "publishing")
            {
                view.Publishing.Show(project, new ContentEditorPublishingSettings());
                control = "PublishingStatus";
            }
            else if (surface == "connection")
            {
                view.Connection.Show();
                control = "ConnectionStatus";
            }
            else if (surface == "creation")
            {
                view.GetComponentInChildren<ContentEditorPackDialogView>(true).Show();
                control = "Error";
            }

            view.RenderStatus("The operation could not finish.", true);
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                Does.Contain("The operation could not finish.")
            );
            Assert.That(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name == control && button.interactable),
                Is.False
            );
        }

        [TestCase(1)]
        [TestCase(3)]
        public void RenderValidationErrors_UnknownDocument_ShowsMessagesWithoutLinks(int count)
        {
            view.RenderValidationErrors(
                Enumerable
                    .Range(0, count)
                    .Select(index => new ContentEditorValidationIssue(
                        new InvalidDataException("Failure " + index)
                    ))
                    .ToArray()
            );
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Count(text => text.text.StartsWith("Failure ")),
                Is.EqualTo(count)
            );
            Assert.That(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name is "OpenInvalidField" or "OpenValidationIssue"),
                Is.False
            );
        }

        [Test]
        public void ShowFailure_WithoutACorrection_CanBeClosed()
        {
            view.ModManager.ShowFailure("The download failed.", null, null);
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>();

            dialog.GetComponentsInChildren<Button>().Single().onClick.Invoke();

            Assert.That(dialog.gameObject.activeSelf, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyXml_MalformedOfficerXml_FocusesTheErrorAndClearsItOnDiscard(bool validate)
        {
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Tab3")
                .onClick.Invoke();
            TMP_InputField input = view.GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "AdvancedXml");
            string accepted = input.text;
            const string draft = "<Officer>\r\n  <TypeID>\r\n</Officer>";
            XmlException error = Assert.Throws<XmlException>(() => XElement.Parse(draft));
            int lineStart = draft
                .Split('\n')
                .Take(error.LineNumber - 1)
                .Sum(line => line.Length + 1);
            input.text = draft;

            if (validate)
                Assert.That(
                    view.CommitFields("Fix the highlighted fields before validating."),
                    Is.False
                );
            else
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ApplyXml")
                    .onClick.Invoke();

            Assert.That(input.stringPosition, Is.EqualTo(lineStart + error.LinePosition - 1));
            Transform notice = view.GetComponentsInChildren<Transform>()
                .Single(child => child.name == "Notification");
            Assert.That(
                notice.GetComponentInChildren<TMP_Text>().text,
                Does.StartWith($"Line {error.LineNumber}")
            );

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "DiscardXml")
                .onClick.Invoke();
            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Discard")
                .onClick.Invoke();

            Assert.That(notice.gameObject.activeSelf, Is.False);
            Assert.That(input.text, Is.EqualTo(accepted));
        }

        [Test]
        public void CommitFields_RejectedFormInput_ShowsTheValidationFeedback()
        {
            ContentPackEditorCatalog officers = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            SelectRecord(officers.Records[0]);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field?.MemberName == "TypeID");
            field.GetComponentInChildren<TMP_InputField>().text = officers.Records[1].ID;
            const string message = "Fix the highlighted fields before validating.";

            Assert.That(view.CommitFields(message), Is.False);

            Assert.That(field.HasRejectedDraft, Is.True);
            Transform notice = view.GetComponentsInChildren<Transform>()
                .Single(child => child.name == "Notification");
            Assert.That(notice.GetComponentInChildren<TMP_Text>().text, Is.EqualTo(message));
        }

        [Test]
        public void RevertField_RejectedValue_ClearsItsInlineError()
        {
            var officers = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records;
            SelectRecord(officers[0]);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(control => control.Field?.MemberName == "TypeID");
            TMP_InputField input = field.GetComponentInChildren<TMP_InputField>();
            string accepted = input.text;
            input.text = officers[1].ID;
            field.Commit();

            Assert.That(field.HasError, Is.True);
            Assert.That(
                view.GetComponentsInChildren<Transform>()
                    .Any(child => child.name == "Notification"),
                Is.False
            );

            field
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "Revert")
                .onClick.Invoke();

            Assert.That(field.HasError, Is.False);
            Assert.That(input.text, Is.EqualTo(accepted));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LeaveInspector_RejectedOfficerDraft_CanKeepEditingOrDiscard(bool changeTab)
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            ContentPackEditorRecord officer = catalog.Records[0];
            ContentPackEditorRecord otherOfficer = catalog.Records[1];
            SelectRecord(officer);
            ContentEditorFieldView id = Field("TypeID");
            TMP_InputField input = id.GetComponentInChildren<TMP_InputField>();
            input.text = otherOfficer.ID;
            const string acceptedName = "Renamed officer";
            Field("DisplayName").GetComponentInChildren<TMP_InputField>().text = acceptedName;

            Navigate();
            Assert.That(id.HasRejectedDraft, Is.True);
            Assert.That(input.text, Is.EqualTo(otherOfficer.ID));
            ClickNavigationDecision("Keep editing");

            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Null);
            Assert.That(input.gameObject.activeInHierarchy, Is.True);
            Assert.That(input.text, Is.EqualTo(otherOfficer.ID));
            Navigate();
            ClickNavigationDecision("Discard");

            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Null);
            ContentPackEditorRecord accepted = catalog.Records.Single(item =>
                item.ID == officer.ID
            );
            Assert.That(accepted.Name, Is.EqualTo(acceptedName));
            Assert.That(accepted.GetField("TypeID").Value, Is.EqualTo(officer.ID));
            if (changeTab)
            {
                TMP_InputField xml = view.GetComponentsInChildren<TMP_InputField>()
                    .Single(control => control.name == "AdvancedXml");
                Assert.That(
                    XElement.Parse(xml.text).Element("TypeID")?.Value,
                    Is.EqualTo(officer.ID)
                );
            }
            else
                Assert.That(Field("TypeID").Field.Record.ID, Is.EqualTo(otherOfficer.ID));

            ContentEditorFieldView Field(string member) =>
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(control => control.Field?.MemberName == member);

            void Navigate()
            {
                if (changeTab)
                    view.GetComponentsInChildren<Button>()
                        .Single(button => button.name == "Tab3")
                        .onClick.Invoke();
                else
                    SelectRecord(otherOfficer);
            }
        }

        [Test]
        public void LeaveInspector_RejectedColorDraft_CanDiscardAndSelectAnotherRecord()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            view.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Colors")
                .onClick.Invoke();
            ContentEditorColorPickerView picker =
                view.GetComponentsInChildren<ContentEditorColorPickerView>()
                    .Single(control => control.Field.MemberName == "PrimaryColorHex");
            ContentPackEditorField color = picker.Field;
            string accepted = color.Value;
            TMP_InputField input = picker.GetComponentInChildren<TMP_InputField>();
            input.text = "ZZZZZZ";
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();

            SelectRecord(officer);
            Assert.That(input.text, Is.EqualTo("ZZZZZZ"));
            ClickNavigationDecision("Discard");

            Assert.That(color.Value, Is.EqualTo(accepted));
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "RecordName")
                    .text,
                Is.EqualTo(officer.Name)
            );
        }

        [Test]
        public void LeaveInspector_PendingArcDraft_DiscardsRejectedAngle()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First(record => record.ID == "CSAL001");
            OpenHardpoints(ship);
            ContentEditorFiringArc arc = OpenArcDetails();
            TMP_InputField angle = arc.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.transform.parent.name == "Top");
            string original = ship.Element.ToString();
            const string draft = "-";
            angle.text = draft;
            angle.onEndEdit.Invoke(angle.text);
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();

            SelectRecord(officer);
            Assert.That(angle.text, Is.EqualTo(draft));
            ClickNavigationDecision("Discard");

            Assert.That(ship.Element.ToString(), Is.EqualTo(original));
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "RecordName")
                    .text,
                Is.EqualTo(officer.Name)
            );
        }

        [Test]
        public void LeaveInspector_InvalidElevation_KeepsValidSweepOnDiscard()
        {
            ContentPackEditorRecord ship = FindTestShip();
            OpenHardpoints(ship);
            ContentEditorFiringArc arc = OpenArcDetails();
            TMP_InputField top = AngleInput(arc, "Top");
            TMP_InputField sweep = AngleInput(arc, "Sweep");
            top.text = "-";
            top.onEndEdit.Invoke(top.text);
            sweep.text = "15.5";
            sweep.onEndEdit.Invoke(sweep.text);

            SelectRecord(FirstOfficer());
            ClickNavigationDecision("Discard");

            FiringArcSector accepted = ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .First()
                .Component.FiringArcs[0];
            Assert.That(accepted.SweepDegrees, Is.EqualTo(15.5f));
            Assert.That(accepted.MaxElevationDegrees, Is.EqualTo(90f));
        }

        [Test]
        public void SwitchHardpointPanel_RejectedRange_CanDiscardBeforeEditingArcs()
        {
            ContentPackEditorRecord ship = FindTestShip();
            XElement mount = ship.GetShipHardpoints().First();
            project.SetHardpointFiringArc(
                ship,
                mount,
                new[]
                {
                    new FiringArcSector
                    {
                        SweepDegrees = 90,
                        MinElevationDegrees = -40,
                        MaxElevationDegrees = 10,
                    },
                }
            );
            OpenHardpoints(ship);
            HardpointRangeInput().SetTextWithoutNotify("-");
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ArcPanel")
                .onClick.Invoke();
            Assert.That(view.GetComponentInChildren<ContentEditorFiringArc>(), Is.Null);
            Assert.That(HardpointRangeInput().text, Is.EqualTo("-"));
            ClickNavigationDecision("Discard");
            ContentEditorFiringArc arc = OpenArcDetails();
            TMP_InputField bottom = AngleInput(arc, "Bottom");
            TMP_InputField top = AngleInput(arc, "Top");
            bottom.SetTextWithoutNotify("30");
            top.SetTextWithoutNotify("50");
            SelectRecord(FirstOfficer());
            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Null);

            FiringArcSector accepted = ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .First()
                .Component.FiringArcs[0];
            Assert.That(accepted.MinElevationDegrees, Is.EqualTo(30f));
            Assert.That(accepted.MaxElevationDegrees, Is.EqualTo(50f));
        }

        [Test]
        public void SelectComponent_RejectedDraft_KeepsSelectionUntilDiscard()
        {
            ContentPackEditorRecord ship = FindTestShip();
            ship.ShipHardpoints.Elements().Skip(1).Remove();
            int index = ship.GetShipHardpoints().Count();
            project.AddShipComponent(ship, nameof(Hardpoint), facing: 90);
            ContentEditorFormView form = OpenHardpoints(ship);
            TMP_InputField range = HardpointRangeInput();
            range.SetTextWithoutNotify("-");
            SelectPart();
            Assert.That(form.ComponentSelection.Index, Is.Zero);
            ClickNavigationDecision("Keep editing");
            Assert.That(form.ComponentSelection.Index, Is.Zero);
            Assert.That(range.text, Is.EqualTo("-"));

            SelectPart();
            ClickNavigationDecision("Discard");
            Assert.That(form.ComponentSelection.Index, Is.EqualTo(index));

            void SelectPart() =>
                form.GetComponentsInChildren<ContentEditorComponentRowView>()
                    .Single(row => row.Index == index)
                    .OnPointerDown(
                        new PointerEventData(EventSystem.current)
                        {
                            button = PointerEventData.InputButton.Left,
                        }
                    );
        }

        [Test]
        public void SelectWeaponBank_RejectedDraft_ChangesSelectionAfterDiscard()
        {
            ContentPackEditorRecord ship = FindTestShip();
            XElement banks = ship.GetShipHardpoints().First().Element("Banks");
            XElement second = new(banks.Elements().First());
            second.SetAttributeValue("BankID", "second");
            banks.Add(second);
            ContentEditorFormView form = OpenHardpoints(ship);
            HardpointRangeInput().SetTextWithoutNotify("-");
            TMP_Dropdown picker = HardpointPicker(form, "Weapon bank");

            picker.value = 1;
            Assert.That(picker.value, Is.Zero);
            ClickNavigationDecision("Discard");

            Assert.That(HardpointPicker(form, "Weapon bank").value, Is.EqualTo(1));
            Assert.That(form.ComponentSelection.BankIndex, Is.EqualTo(1));
        }

        [Test]
        public void SelectArcRegion_PendingAngleText_OnlyPromptsForRejectedInput()
        {
            ContentPackEditorRecord ship = FindTestShip();
            project.SetHardpointFiringArc(
                ship,
                ship.GetShipHardpoints().First(),
                new[]
                {
                    new FiringArcSector { SweepDegrees = 70, MaxElevationDegrees = 10 },
                    new FiringArcSector
                    {
                        StartDegrees = 180,
                        SweepDegrees = 40,
                        MaxElevationDegrees = 20,
                    },
                }
            );
            OpenHardpoints(ship);
            ContentEditorFiringArc arc = OpenArcDetails();
            TMP_InputField sweep = AngleInput(arc, "Sweep");
            TMP_InputField top = AngleInput(arc, "Top");
            TMP_Dropdown region = arc.GetComponentsInChildren<TMP_Dropdown>().Single();
            sweep.text = "70.00";
            Assert.That(arc.HasDraft, Is.False);

            region.value = 1;
            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Null);
            Assert.That(sweep.text, Is.EqualTo("40"));
            top.text = "-";
            top.onEndEdit.Invoke(top.text);
            region.value = 0;
            Assert.That(region.value, Is.EqualTo(1));
            ClickNavigationDecision("Discard");

            Assert.That(region.value, Is.Zero);
            Assert.That(top.text, Is.EqualTo("10"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ArcEdits_RejectedAngle_WaitsForDiscard(bool fromModel)
        {
            ContentPackEditorRecord ship = FindTestShip();
            XElement mount = ship.GetShipHardpoints().First();
            project.SetHardpointFiringArc(
                ship,
                mount,
                new[]
                {
                    new FiringArcSector { SweepDegrees = 60, MaxElevationDegrees = 10 },
                }
            );
            OpenHardpoints(ship);
            ContentEditorFiringArc arc = OpenArcDetails();
            TMP_InputField top = AngleInput(arc, "Top");
            const string rejected = "-";
            top.SetTextWithoutNotify(rejected);
            top.onEndEdit.Invoke(top.text);
            string original = mount.ToString();
            var drawnArc = new FiringArcSector { SweepDegrees = 100, MaxElevationDegrees = 20 };

            view.GetComponentInChildren<ContentEditorFormView>().Refresh(rebind: false);
            Assert.That(
                arc.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "FiringArcSummary")
                    .text,
                Is.EqualTo("Enter a number for each angle.")
            );
            if (fromModel)
            {
                arc.EditFromModel(drawnArc, complete: false);
                Assert.That(top.text, Is.EqualTo(rejected));
                arc.EditFromModel(null, complete: false);
                Assert.That(top.text, Is.EqualTo(rejected));
            }
            EditArc();
            Assert.That(mount.ToString(), Is.EqualTo(original));
            ClickNavigationDecision("Keep editing");
            Assert.That(top.text, Is.EqualTo(rejected));

            EditArc();
            ClickNavigationDecision("Discard");
            var saved = ContentEditorContentSections
                .ReadShipHardpoints(ship)
                .First()
                .Component.FiringArcs;
            Assert.That(saved, Has.Count.EqualTo(fromModel ? 1 : 2));
            Assert.That(saved[0].SweepDegrees, Is.EqualTo(fromModel ? 100 : 60));
            Assert.That(saved[0].MaxElevationDegrees, Is.EqualTo(fromModel ? 20 : 10));

            void EditArc()
            {
                if (fromModel)
                    arc.EditFromModel(drawnArc, complete: true);
                else
                    arc.GetComponentsInChildren<Button>()
                        .Single(button => button.name == "AddFireArc")
                        .onClick.Invoke();
            }
        }

        [Test]
        public void EditRangeFromModel_RejectedRange_WaitsForDiscard()
        {
            ContentPackEditorRecord ship = FindTestShip();
            ContentEditorFormView form = OpenHardpoints(ship);
            TMP_InputField range = HardpointRangeInput();
            range.SetTextWithoutNotify("-");
            range.onEndEdit.Invoke(range.text);
            string original = ship.Element.ToString();
            MethodInfo edit = typeof(ContentEditorFormView).GetMethod(
                "EditRangeFromModel",
                BindingFlags.Instance | BindingFlags.NonPublic
            );

            edit.Invoke(form, new object[] { 100d, false });
            Assert.That(range.text, Is.EqualTo("-"));
            edit.Invoke(form, new object[] { 100d, true });
            Assert.That(ship.Element.ToString(), Is.EqualTo(original));
            ClickNavigationDecision("Discard");

            Assert.That(range.text, Is.EqualTo("100"));
            Assert.That(
                ContentEditorContentSections.ReadShipHardpoints(ship)[0].Component.Banks[0].Range,
                Is.EqualTo(100d)
            );
        }

        [Test]
        public void OpenValidationLink_KeepEditing_PreservesTheCorrection()
        {
            ContentPackEditorRecord officer = FirstOfficer();
            SelectRecord(officer);
            TMP_InputField id = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field?.MemberName == "TypeID")
                .GetComponentInChildren<TMP_InputField>();
            id.text = officer.Catalog.Records[1].ID;
            const string message = "The officer document has a validation issue.";
            view.RenderValidationIssue(
                new ContentEditorValidationIssue(
                    new InvalidOperationException(message),
                    officer.Catalog.Document.Address,
                    blocksSave: true
                )
            );
            Button link = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField");

            link.onClick.Invoke();
            ClickNavigationDecision("Keep editing");

            Assert.That(link.gameObject.activeInHierarchy, Is.True);
            Assert.That(
                link.transform.parent.Find("Text").GetComponent<TMP_Text>().text,
                Is.EqualTo(message)
            );
            link.onClick.Invoke();
            ClickNavigationDecision("Discard");
            Assert.That(link.gameObject.activeInHierarchy, Is.False);
            Assert.That(
                view.GetComponentsInChildren<TMP_InputField>()
                    .Any(input => input.name == "AdvancedXml"),
                Is.True
            );
        }

        [Test]
        public void ExpandCatalogGroup_PendingXml_KeepsTheCurrentInspector()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Tab3")
                .onClick.Invoke();
            TMP_InputField source = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "AdvancedXml");
            source.text = "<Officer>";

            SelectPage(navigation.Find("units/Capital ships"));

            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Null);
            Assert.That(source.gameObject.activeInHierarchy, Is.True);
            Assert.That(source.text, Is.EqualTo("<Officer>"));
        }

        /// <summary>
        /// Finds the capital ship used for hardpoint editing checks.
        /// </summary>
        /// <returns>The fixture's capital ship definition.</returns>
        private ContentPackEditorRecord FindTestShip() =>
            project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First(record => record.ID == "CSAL001");

        /// <summary>
        /// Finds the first officer in the project.
        /// </summary>
        /// <returns>The officer used for navigation checks.</returns>
        private ContentPackEditorRecord FirstOfficer() =>
            project.GetCatalogs().First(catalog => catalog.Name == "Officers").Records.First();

        /// <summary>
        /// Opens the hardpoint editor through its tab.
        /// </summary>
        /// <param name="ship">The ship whose hardpoints will be displayed.</param>
        /// <returns>The active form.</returns>
        private ContentEditorFormView OpenHardpoints(ContentPackEditorRecord ship)
        {
            SelectRecord(ship);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ComponentsTab")
                .onClick.Invoke();
            return view.GetComponentInChildren<ContentEditorFormView>();
        }

        /// <summary>
        /// Expands the firing arc's numeric controls.
        /// </summary>
        /// <returns>The active arc editor.</returns>
        private ContentEditorFiringArc OpenArcDetails()
        {
            var arc = view.GetComponentInChildren<ContentEditorFiringArc>();
            if (arc == null)
            {
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ArcPanel")
                    .onClick.Invoke();
                arc = view.GetComponentInChildren<ContentEditorFiringArc>();
            }
            UIComponentTestHelper.InvokeLifecycle(arc, "Awake");
            if (!arc.GetComponentsInChildren<TMP_InputField>().Any())
                arc.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "FiringArcOptions")
                    .onClick.Invoke();
            return arc;
        }

        /// <summary>
        /// Finds a visible angle input.
        /// </summary>
        /// <param name="arc">The current firing arc editor.</param>
        /// <param name="name">The name of the angle's row.</param>
        /// <returns>The numeric input.</returns>
        private static TMP_InputField AngleInput(ContentEditorFiringArc arc, string name) =>
            arc.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.transform.parent.name == name);

        /// <summary>
        /// Finds the range field for the active weapon bank.
        /// </summary>
        /// <returns>The numeric range input.</returns>
        private TMP_InputField HardpointRangeInput() =>
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field?.MemberName == "Range")
                .GetComponentInChildren<TMP_InputField>();

        /// <summary>
        /// Finds the collection picker identified by its heading.
        /// </summary>
        /// <param name="form">The form displaying the hardpoint controls.</param>
        /// <param name="heading">The picker heading.</param>
        /// <returns>The requested dropdown.</returns>
        private static TMP_Dropdown HardpointPicker(ContentEditorFormView form, string heading) =>
            form.GetComponentsInChildren<CollectionEditorView>()
                .Single(picker =>
                    picker.GetComponentsInChildren<TMP_Text>().Any(text => text.text == heading)
                )
                .GetComponentInChildren<TMP_Dropdown>();

        /// <summary>
        /// Chooses an action in the draft navigation prompt.
        /// </summary>
        /// <param name="label">The visible text of the action button.</param>
        private void ClickNavigationDecision(string label) =>
            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == label)
                .onClick.Invoke();

        [TestCase(1024, 600)]
        [TestCase(1600, 900)]
        [TestCase(2560, 1440)]
        public void ShowFailure_LongExternalMessage_KeepsActionsInsideWindow(int width, int height)
        {
            RectTransform window = (RectTransform)view.transform;
            window.sizeDelta = new Vector2(width, height);
            string message =
                "<size=200>"
                + string.Join(
                    " ",
                    Enumerable.Repeat("A long external package name or error path.", 100)
                )
                + "</size>";
            view.ModManager.ShowFailure(message, "Retry operation", () => { }, message);
            Canvas.ForceUpdateCanvases();
            ActionDialogView dialog = view.GetComponentsInChildren<ActionDialogView>()
                .Single(item => item.name == "Confirmation");
            foreach (Button button in dialog.GetComponentsInChildren<Button>())
            {
                Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                    window,
                    button.transform
                );
                Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(window.rect.yMin));
                Assert.That(bounds.max.y, Is.LessThanOrEqualTo(window.rect.yMax));
                Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(window.rect.xMin));
                Assert.That(bounds.max.x, Is.LessThanOrEqualTo(window.rect.xMax));
            }
            Assert.That(
                dialog
                    .GetComponentsInChildren<TMP_Text>()
                    .Where(text => text.text == message)
                    .All(text => !text.richText),
                Is.True
            );
        }

        [Test]
        public void ShowMissingPack_OpenModManager_RequestsBrowseAndPreservesProject()
        {
            ContentEditorPage? requested = null;
            view.ModManagerRequested += page => requested = page;
            string[] documents = project.AllDocuments.Select(document => document.Text).ToArray();

            view.ShowMissingPack("Game pack 'fotg' couldn't be found in this installation.");
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>();
            Button open = dialog
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == "Open mod manager"
                );
            open.onClick.Invoke();

            Assert.That(requested, Is.EqualTo(ContentEditorPage.Browse));
            Assert.That(dialog.gameObject.activeSelf, Is.False);
            Assert.That(
                project.AllDocuments.Select(document => document.Text),
                Is.EqualTo(documents)
            );
        }

        [Test]
        public void ShowMissingPack_Cancel_DoesNotNavigate()
        {
            bool requested = false;
            view.ModManagerRequested += _ => requested = true;
            view.ShowMissingPack("Game pack 'fotg' couldn't be found in this installation.");
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>();

            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Cancel")
                .onClick.Invoke();

            Assert.That(requested, Is.False);
            Assert.That(dialog.gameObject.activeSelf, Is.False);
        }

        [TestCase("Install and continue", true)]
        [TestCase("Import from file", false)]
        public void ShowMissingPack_RecoveryAction_RoutesOnlyTheSelectedAction(
            string action,
            bool installs
        )
        {
            int installed = 0;
            int imported = 0;
            view.ShowMissingPack(
                "This content needs FotG 1.0.0.",
                "Install and continue",
                () => installed++,
                () => imported++
            );

            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == action)
                .onClick.Invoke();

            Assert.That(installed, Is.EqualTo(installs ? 1 : 0));
            Assert.That(imported, Is.EqualTo(installs ? 0 : 1));
        }

        [Test]
        public void ShowMissingPack_CreationDialogOpen_ClosesItBeforeBrowsing()
        {
            ContentEditorPackDialogView creation =
                view.GetComponentInChildren<ContentEditorPackDialogView>(true);
            creation.Show();
            bool creationOpenOnNavigation = true;
            view.ModManagerRequested += _ => creationOpenOnNavigation = creation.IsOpen;
            view.ShowMissingPack("Game pack 'fotg' couldn't be found in this installation.");

            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == "Open mod manager"
                )
                .onClick.Invoke();

            Assert.That(creationOpenOnNavigation, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ShowMissingPack_PublishingOpen_RequiresDraftClosureBeforeBrowsing(bool closes)
        {
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            bool closed = false;
            bool navigated = false;
            view.Publishing.CloseRequested += () =>
            {
                closed = true;
                if (closes)
                    view.Publishing.Hide();
            };
            view.ModManagerRequested += _ => navigated = true;
            view.ShowMissingPack("Game pack 'fotg' couldn't be found in this installation.");

            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == "Open mod manager"
                )
                .onClick.Invoke();

            Assert.That(closed, Is.True);
            Assert.That(navigated, Is.EqualTo(closes));
        }

        [Test]
        public void RenderProject_GameplayMod_ShowsCodeMenuOnlyInProjectWorkspace()
        {
            var button = MenuHeading("Code");
            Assert.IsFalse(button.gameObject.activeSelf);
            view.ApplySettings(new ContentEditorSettings { CodeNoticeAcknowledged = true });
            using var mod = CreateGameplayMod();
            workspace.RenderProject(mod, assets);
            Assert.IsTrue(button.gameObject.activeSelf);
            button.onClick.Invoke();
            Assert.AreEqual(1, view.GetComponentsInChildren<ContextMenuCommandView>().Length);
            view.SetWorkspaceNavigation(ContentEditorPage.Library);
            Assert.IsFalse(button.gameObject.activeSelf);
        }

        [Test]
        public void RenderProject_FirstCodeClick_ResumesMenuOnlyAfterExplicitAcknowledgement()
        {
            using var mod = CreateGameplayMod();
            workspace.RenderProject(mod, assets);
            int acknowledgements = 0;
            view.CodeNoticeAcknowledged += () => acknowledgements++;
            var code = MenuHeading("Code");
            code.onClick.Invoke();

            var prompt = view.GetComponentInChildren<ActionDialogView>();
            Assert.IsTrue(view.TryCancel());
            Assert.IsTrue(prompt.gameObject.activeSelf);
            Assert.AreEqual(0, acknowledgements);
            Assert.IsEmpty(view.GetComponentsInChildren<ContextMenuCommandView>());
            Assert.IsTrue(
                prompt
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.text.Contains("C# modding is experimental.")
                        && label.text.Contains("source code")
                    )
            );

            Click(prompt, "Confirm");
            Assert.AreEqual(1, acknowledgements);
            Assert.AreEqual(1, view.GetComponentsInChildren<ContextMenuCommandView>().Length);
            Assert.IsTrue(view.TryCancel());
            code.onClick.Invoke();
            Assert.IsFalse(prompt.gameObject.activeSelf);
            Assert.AreEqual(1, view.GetComponentsInChildren<ContextMenuCommandView>().Length);
        }

        [Test]
        public void HoverMenu_CrossingCode_WaitsForCommandBeforeShowingNotice()
        {
            using var mod = CreateGameplayMod();
            workspace.RenderProject(mod, assets);
            MenuHeading("View").onClick.Invoke();
            view.HoverMenu(MenuHeading("Code"));
            Assert.IsNull(view.GetComponentInChildren<ActionDialogView>());

            view.GetComponentsInChildren<ContextMenuCommandView>()
                .Single()
                .OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            var prompt = view.GetComponentInChildren<ActionDialogView>();
            Click(prompt, "Confirm");
            Assert.IsTrue(
                prompt
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == "Create C# project")
            );
        }

        [TestCase(EventModifiers.Control)]
        [TestCase(EventModifiers.Command)]
        public void HandleKeyboardShortcut_FirstBuild_ResumesOnceAfterConfirmation(
            EventModifiers modifier
        )
        {
            using var mod = CreateGameplayMod();
            new ContentEditorCodeProject(mod).Create();
            workspace.RenderProject(mod, assets);
            int builds = 0;
            view.BuildRequested += () => builds++;
            var key = new Event
            {
                type = EventType.KeyDown,
                keyCode = KeyCode.B,
                modifiers = modifier,
            };

            Assert.IsTrue(view.HandleKeyboardShortcut(key));
            Assert.AreEqual(0, builds);
            Click(view.GetComponentInChildren<ActionDialogView>(), "Confirm");
            Assert.AreEqual(1, builds);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_FinderButtonOverrideCleared_RestoresItsAuthoredPosition(
            bool openAnotherProject
        )
        {
            string source = TestContent.Pack.Definition.ID;
            string content = TestContent.Pack.ContentRootPath;
            project = ContentPackEditorStorage.CreateInFolder(
                content,
                source,
                Path.Combine(folder, "finder-edit"),
                "finder-edit",
                "Finder edit",
                "1.0.0"
            );
            workspace.RenderProject(project, assets);
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation
                .Find("interfaces")
                .Children.Single(node => node.Caption == "Finder window (ships)");
            SelectPage(page);
            RawImage button = view.GetComponentInChildren<FinderWindowView>()
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name.EndsWith("ShipButtonImage", StringComparison.Ordinal));
            RectInt original = UILayout.GetSourceRect(button.rectTransform);
            Vector2Int delta = new(-8, 6);
            Assert.That(
                button.GetComponent<ContentEditorArtworkEditTarget>().Nudge(delta),
                Is.True
            );
            Assert.That(
                UILayout.GetSourceRect(button.rectTransform).position,
                Is.EqualTo(original.position + delta)
            );

            if (openAnotherProject)
            {
                workspace.ClearProject();
                project = ContentPackEditorStorage.CreateInFolder(
                    content,
                    source,
                    Path.Combine(folder, "finder-next"),
                    "finder-next",
                    "Finder next",
                    "1.0.0"
                );
                workspace.RenderProject(project, assets);
                navigation.Render(project.GetCatalogs());
                SelectPage(navigation.Find(page.Key));
            }
            else
            {
                Assert.That(project.Undo(), Is.True);
                workspace.RenderProject(project, assets);
            }

            Assert.That(button.gameObject.activeInHierarchy, Is.True);
            Assert.That(UILayout.GetSourceRect(button.rectTransform), Is.EqualTo(original));
        }

        [Test]
        public void ShowEditedAudioClip_ReplacingAVisibleWeaponSound_KeepsInspectorScrollPosition()
        {
            var form = OpenHardpoints(FindTestShip());
            var area = form.GetComponent<ScrollAreaLayout>().ScrollArea;
            var row = form.GetComponentsInChildren<ContentEditorAudioRowView>().First();
            string source = Path.Combine(folder, "weapon.wav");
            File.WriteAllText(source, "sample");
            ContentEditorAudioEdits.Import(project, row.Clip, source, true);
            form.Refresh();
            row = form.GetComponentsInChildren<ContentEditorAudioRowView>()
                .First(item => item.Clip.FilePath != null);
            var clip = row.Clip;
            float top = -((RectTransform)row.transform).anchoredPosition.y;
            area.RevealContentRect(top - area.ViewportHeight / 2, area.ViewportHeight);
            float offset = area.ContentRoot.anchoredPosition.y;
            Assert.That(top, Is.GreaterThan(offset));
            ContentEditorAudioEdits.Import(project, clip, source, false);

            workspace.RenderProject(project, assets);
            view.ShowEditedAudioClip(clip, false);

            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(1));
        }

        [Test]
        public void RenderProject_HardpointHistory_KeepsTheSelectedMount()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First(record => record.ID == "CSAL001");
            SelectRecord(ship);
            ContentPackEditorField aftRange = ship.GetFields()
                .Last(field =>
                    field.MemberName == "Range"
                    && ContentEditorContentSections.GetShipComponent(field)?.Name
                        == nameof(Hardpoint)
                );
            string original = aftRange.Value;
            view.ShowField(aftRange, null);
            Assert.That(VisibleRange(), Is.EqualTo(original));

            project.SetField(aftRange, "41.75");
            Assert.That(project.Undo(), Is.True);
            workspace.RenderProject(project, assets);
            Assert.That(VisibleRange(), Is.EqualTo(original));

            Assert.That(project.Redo(), Is.True);
            workspace.RenderProject(project, assets);
            Assert.That(VisibleRange(), Is.EqualTo("41.75"));
            Assert.That(
                view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "FitCombatMap")
                    .transform.parent.name,
                Is.EqualTo("ModelActions")
            );

            string VisibleRange() =>
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(row => row.Field.MemberName == "Range")
                    .Field.Value;
        }

        [Test]
        public void RenderProject_HardpointEdits_UpdateTheWorkspaceAndUndo()
        {
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            ship.ShipHardpoints.Remove();
            XElement bow = ContentEditorUnitFactory.AddShipComponent(
                ship.Element,
                nameof(Hardpoint),
                null,
                null,
                0
            );
            bow.SetAttributeValue("ComponentID", "bow");
            XElement port = ContentEditorUnitFactory.AddShipComponent(
                ship.Element,
                nameof(Hardpoint),
                null,
                null,
                270
            );
            port.SetAttributeValue("ComponentID", "port");
            ship.Element.Element("Model")?.Remove();
            SelectRecord(ship);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ComponentsTab")
                .onClick.Invoke();
            Assert.IsFalse(project.IsDirty);

            var click = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };
            view.GetComponentsInChildren<ContentEditorComponentRowView>()
                .Single(row => row.Index == 1)
                .OnPointerDown(click);
            TMP_InputField range = HardpointRangeInput();
            range.SetTextWithoutNotify("-");
            AddComponent();
            ClickNavigationDecision("Keep editing");
            Assert.AreEqual("-", range.text);
            AddComponent();
            ClickNavigationDecision("Discard");
            view.GetComponentsInChildren<ContextMenuCommandView>()
                .Single(command =>
                    command
                        .GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text == "Hardpoint")
                )
                .OnPointerClick(click);
            XElement added = ship.GetShipHardpoints().Last();
            Assert.AreEqual("hardpoint-1", (string)added.Attribute("ComponentID"));
            Assert.AreEqual(270, (int)added.Element("FacingDegrees"));

            Assert.AreEqual(
                "main",
                (string)added.Element("Banks").Element("Bank").Attribute("BankID")
            );

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "RemoveShipComponent")
                .onClick.Invoke();
            Assert.That(ship.GetShipHardpoints().Count(), Is.EqualTo(3));
            ClickNavigationDecision("Remove component");
            Assert.That(ship.GetShipHardpoints().Count(), Is.EqualTo(2));
            Assert.IsTrue(project.Undo());
            ContentPackEditorRecord restored = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships")
                .Records.First();
            Assert.AreEqual(
                "hardpoint-1",
                (string)restored.GetShipHardpoints().Last().Attribute("ComponentID")
            );

            void AddComponent() =>
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "AddShipComponent")
                    .onClick.Invoke();
        }

        [Test]
        public void HasTextFocus_DestroyedSelection_ReturnsFalse()
        {
            GameObject eventSystem = new("EventSystem");
            GameObject selection = new("Selected control");
            selection.transform.SetParent(eventSystem.transform, false);
            try
            {
                var events = eventSystem.AddComponent<EditModeEventSystem>();
                events.SetSelectedGameObject(selection);
                UnityEngine.Object.DestroyImmediate(selection);

                Assert.That(ReferenceEquals(events.currentSelectedGameObject, selection), Is.True);
                Assert.That(view.HasTextFocus, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(eventSystem);
            }
        }

        [Test]
        public void ShowImagePreview_OpenFileLocation_CallsTheSourceFolderAction()
        {
            bool opened = false;
            view.ShowImagePreview(Texture2D.whiteTexture, "Pack/illustration", () => opened = true);

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenFileLocation")
                .onClick.Invoke();

            Assert.That(opened, Is.True);
        }

        [UnityTest]
        public IEnumerator ShowModelPreview_Dragged_RendersTheNewAngle()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Model preview capture requires a graphics device.");

            ImagePreviewView overlay = view.GetComponentInChildren<ImagePreviewView>(true);
            ContentEditorModelPreview model =
                overlay.GetComponentInChildren<ContentEditorModelPreview>(true);
            var loading = model.ShowAsync(
                overlay,
                assets,
                "Application/MainMenu/Models/medallion_rebel",
                null
            );
            yield return new WaitUntil(() => loading.IsCompleted);
            loading.GetAwaiter().GetResult();

            RenderTexture preview = (RenderTexture)model.GetComponent<RawImage>().texture;
            Color32[] initial = ReadModelPreviewPixels(preview);
            Assert.That(
                initial.Any(pixel => !pixel.Equals(initial[0])),
                Is.True,
                "The model must be visible over the background."
            );
            PointerEventData drag = new(null)
            {
                button = PointerEventData.InputButton.Left,
                delta = new Vector2(120f, -30f),
            };
            model.OnBeginDrag(drag);
            model.OnDrag(drag);
            model.OnEndDrag(drag);
            Assert.That(ReadModelPreviewPixels(preview).SequenceEqual(initial), Is.False);
        }

        [Test]
        public void RequestEditingMode_SimplifiedMode_HidesAdvancedTools()
        {
            TMP_Dropdown mode = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "EditingMode");

            Assert.That(
                mode.options.Select(option => option.text),
                Is.EqualTo(new[] { "Simplified mode", "Full mode" })
            );
            mode.value = 0;
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "CollapseAll")
                .onClick.Invoke();

            Assert.That(
                view.GetComponentsInChildren<ContentEditorRecordRowView>()
                    .Select(row => row.Node.Caption),
                Is.EqualTo(new[] { "Factions", "Galaxy", "Units" })
            );
            Assert.That(
                view.GetComponentsInChildren<Button>().Any(button => button.name == "Tab3"),
                Is.False
            );
        }

        [Test]
        public void RequestEditingMode_OnAnOfficer_PreservesTheSelectedRecord()
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.Last();
            SelectRecord(officer);
            TMP_Dropdown mode = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "EditingMode");

            mode.value = 0;

            TMP_Text title = view.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "RecordName");
            Assert.AreEqual(officer.Name, title.text);
        }

        [Test]
        public void RequestEditingMode_PendingXml_KeepsTheDraftWhileAwaitingDiscard()
        {
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Tab3")
                .onClick.Invoke();
            TMP_InputField input = view.GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "AdvancedXml");
            string draft = input.text + "\n<!-- Pending edit -->";
            input.text = draft;
            TMP_Dropdown mode = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "EditingMode");

            mode.value = 0;

            Assert.That(mode.value, Is.EqualTo(1));
            Assert.That(input.text, Is.EqualTo(draft));
            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Not.Null);
        }

        [Test]
        public void ShowValidationDocument_AdvancedTarget_OpensWithoutChangingSavedMode()
        {
            TMP_Dropdown mode = view.GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "EditingMode");
            mode.value = 0;
            bool changedPreference = false;
            view.EditingModeChanged += _ => changedPreference = true;
            ContentPackEditorCatalog setup = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Starting setup");

            view.ShowValidationDocument(setup, "Galaxy");

            Assert.That(mode.value, Is.EqualTo(1));
            Assert.That(changedPreference, Is.False);
            Assert.That(
                view.GetComponentsInChildren<TMP_Dropdown>()
                    .Any(control => control.name == "SetupTask"),
                Is.True
            );
        }

        [Test]
        public void RenderProject_NewOfficer_OffersTheAudioTabAndEveryVoiceResponse()
        {
            ContentPackEditorRecord officer = project.AddUnit(
                project.GetCatalogs().First(catalog => catalog.Name == "Officers")
            );
            view.RenderProject(project, assets);
            SelectRecord(officer);

            Button audio = view.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Audio");
            audio.onClick.Invoke();

            var library = view.GetComponentInChildren<ContentEditorAudioView>();
            CollectionAssert.AreEquivalent(
                Enum.GetNames(typeof(Rebellion.Game.Units.OfficerVoiceLineType)),
                library.Fields.Select(field => field.MemberName)
            );
            var rows = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Where(row => !row.IsHeading)
                .ToArray();
            Assert.IsNotEmpty(rows);
            Assert.IsTrue(
                rows.All(row =>
                    row.transform.Find("Replace").GetComponentInChildren<TMP_Text>().text
                    == "Add clip…"
                )
            );
        }

        [Test]
        public void RenderProject_RemovingAudioClip_CancelsPreviewAndKeepsTheOtherClip()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            string source = ContentEditorUnitAudio
                .GetFields(catalog.Records.First())
                .SelectMany(field => field.Values)
                .First(value => !string.IsNullOrWhiteSpace(value));
            ContentPackEditorRecord officer = project.AddUnit(catalog);
            ContentPackEditorField field = ContentEditorUnitAudio
                .GetFields(officer)
                .Single(item => item.MemberName == "Order");
            project.SetFieldValues(field, new[] { source, source });
            view.RenderProject(project, assets);
            SelectRecord(officer);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Audio")
                .onClick.Invoke();
            int cancelled = 0;
            view.PreviewCancelled += () => cancelled++;
            var control = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Single(item =>
                    !item.IsHeading && item.Clip.Field.MemberName == "Order" && item.Clip.Index == 1
                );
            control.transform.Find("Remove").GetComponent<Button>().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { source }, field.Values);
            Assert.AreEqual(1, cancelled);
        }

        [Test]
        public void ShowPublishedRelease_UploadSucceeded_ShowsTheProjectNotice()
        {
            const string message = "Published team/package v1.0.1.";
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            view.Publishing.SetBusy(true);

            view.ShowPublishedRelease(message, () => { }, Array.Empty<string>());
            view.Publishing.SetBusy(false);

            Assert.That(view.Publishing.IsOpen, Is.False);
            var notice = view.GetComponentsInChildren<Transform>()
                .Single(child => child.name == "Notification");
            Assert.That(notice.GetComponentInChildren<TMP_Text>().text, Is.EqualTo(message));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderConnection_PublishingDialogIsHidden_UpdatesConnectionLabel(bool connected)
        {
            view.Publishing.gameObject.SetActive(false);

            view.Publishing.RenderConnection(connected ? new[] { "Team" } : Array.Empty<string>());

            Assert.That(view.Publishing.IsOpen, Is.False);
            Assert.That(
                view.Publishing.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "ThunderstoreConnection")
                    .GetComponentInChildren<TMP_Text>(true)
                    .text,
                Is.EqualTo(connected ? "Thunderstore connected" : "Connect Thunderstore…")
            );
        }

        [Test]
        public void SetBusy_ConnectionDialogIsHidden_KeepsCancelLabelAvailable()
        {
            Assert.DoesNotThrow(() => view.Connection.SetBusy(true));
            Assert.That(
                view.Connection.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "CloseConnection")
                    .GetComponentInChildren<TMP_Text>(true)
                    .text,
                Is.EqualTo("Cancel")
            );
        }

        [TestCase(true, false, false)]
        [TestCase(false, false, true)]
        [TestCase(true, true, true)]
        public void ShowAfterVerification_ConnectionRequest_OpensOnlySetupOrManagement(
            bool verified,
            bool manageAccount,
            bool opensDialog
        )
        {
            view.Connection.ShowAfterVerification(
                verified ? new[] { "Team" } : Array.Empty<string>(),
                manageAccount
            );

            Assert.That(view.Connection.IsOpen, Is.EqualTo(opensDialog));
        }

        [Test]
        public void ShowProjects_ShortWindowAtHighZoom_KeepsRowsUsableInScrollablePage()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(2000, 636);
            view.ApplySettings(new ContentEditorSettings { Zoom = 1.75f });
            view.ShowProjects();
            ScrollAreaLayout[] lists = view.Projects.GetComponentsInChildren<ScrollAreaLayout>(
                true
            );
            Assert.That(
                lists.Min(list => list.ScrollArea.ViewportHeight),
                Is.GreaterThanOrEqualTo(ContentEditorProjectRowView.Height)
            );
            ScrollAreaLayout page = view.GetComponentsInChildren<ScrollAreaLayout>(true)
                .Single(list => list.name == "ProjectsPage");
            Assert.That(
                page.ScrollArea.ContentRoot.rect.height,
                Is.GreaterThan(page.ScrollArea.ViewportHeight)
            );
        }

        [Test]
        public void HandleKeyboardShortcut_CropIsOpen_MovesSelectionWithArrowKeys()
        {
            string path = System.IO.Path.Combine(folder, "crop.png");
            Texture2D source = new(128, 64);
            try
            {
                System.IO.File.WriteAllBytes(path, source.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
            }
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            view.Publishing.ShowIconCrop(path, _ => { });
            RectTransform selection = view
                .Publishing.ImageCrop.GetComponentsInChildren<RectTransform>()
                .Single(rect => rect.name == "Selection");
            float previous = selection.anchorMin.x;
            Assert.That(
                view.HandleKeyboardShortcut(
                    new Event { type = EventType.KeyDown, keyCode = KeyCode.RightArrow }
                ),
                Is.True
            );
            Assert.That(selection.anchorMin.x, Is.GreaterThan(previous));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Show_ShortWindow_KeepsDialogActionsInsideWindow(bool crop)
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(2000, 636);
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            if (crop)
            {
                string path = System.IO.Path.Combine(folder, "crop.png");
                Texture2D image = new(128, 64);
                try
                {
                    System.IO.File.WriteAllBytes(path, image.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(image);
                }
                view.Publishing.ShowIconCrop(path, _ => { });
            }
            view.Connection.Show();
            view.Connection.RenderConnection(Array.Empty<string>());
            Canvas.ForceUpdateCanvases();
            foreach (
                Button button in view.GetComponentsInChildren<Button>()
                    .Where(button =>
                        button.name == "ClosePublishing"
                        || button.name == "ContinuePublishing"
                        || button.name == "ConnectThunderstore"
                        || button.name == "CloseConnection"
                        || button.name == "CancelCrop"
                        || button.name == "ApplyCrop"
                    )
            )
            {
                var corners = new Vector3[4];
                ((RectTransform)button.transform).GetWorldCorners(corners);
                Assert.That(
                    corners.All(corner =>
                        ((RectTransform)view.transform).rect.Contains(
                            view.transform.InverseTransformPoint(corner)
                        )
                    ),
                    Is.True,
                    button.name
                );
            }
        }

        [Test]
        public void ReadPackageID_IncompleteConnectedDraft_KeepsProjectAvailableWithoutLink()
        {
            ContentEditorPublishingStorage.Save(
                project,
                new ContentEditorPublishingSettings { TeamName = "Team", PackageName = "My Pack" }
            );
            ContentEditorLocalProject local = ContentEditorLocalProject.Read(project.PackRootPath);
            Assert.That(local.Error, Is.Null);
            Assert.That(local.PackageID, Is.Null);
        }

        [Test]
        public void ShowProjects_LocalProjectRow_FillsItsColumnAndShowsVersion()
        {
            view.ShowProjects();
            view.Projects.RenderLocal(new[] { ContentEditorLocalProject.FromProject(project) });
            Canvas.ForceUpdateCanvases();
            ScrollAreaLayout scroll = view
                .Projects.GetComponentsInChildren<ScrollAreaLayout>()
                .Single(item => item.name == "LocalProjects");
            ContentEditorProjectRowView row =
                scroll.GetComponentInChildren<ContentEditorProjectRowView>();

            Assert.That(((RectTransform)row.transform).rect.width, Is.GreaterThan(480));
            Assert.That(
                ((RectTransform)row.transform).rect.width,
                Is.EqualTo(scroll.ScrollArea.ViewportWidth).Within(1)
            );
            Assert.That(
                row.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "summary")
                    .isTextOverflowing,
                Is.False
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ShowProjects_OpenWorkingProject_MarksItsRowForEditing(bool asMod)
        {
            using ContentPackEditorProject working = ContentPackEditorStorage.CreateInFolder(
                project.ContentRootPath,
                TestContent.Pack.Definition.ID,
                System.IO.Path.Combine(folder, "working-project"),
                "active-project-row",
                "Active project row",
                "1.0.0",
                asMod
            );
            view.ShowProjects();
            view.Projects.RenderLocal(new[] { ContentEditorLocalProject.FromProject(working) });
            view.Projects.SetCurrentProject(working);
            Canvas.ForceUpdateCanvases();

            ContentEditorProjectRowView row = view
                .Projects.GetComponentsInChildren<ContentEditorProjectRowView>()
                .Single(item =>
                    item.GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text == working.DisplayName)
                );
            TMP_Text[] captions = row.GetComponentsInChildren<TMP_Text>();

            Assert.That(
                captions.Single(label => label.name == "summary").text,
                Does.EndWith("Open now")
            );
            Assert.That(captions.Select(label => label.text), Does.Contain("Edit"));
        }

        [Test]
        public void TryCancel_NewProjectFromProjects_RetainsTheProjectList()
        {
            view.ShowProjects();
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "NewPack")
                .onClick.Invoke();
            Assert.That(view.GetComponentInChildren<ContentEditorPackDialogView>(), Is.Not.Null);

            view.TryCancel();

            Assert.That(view.Projects.gameObject.activeInHierarchy, Is.True);
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void TryCancel_LeavingModManager_RestoresPreviousWorkspace(
            bool library,
            bool editing
        )
        {
            string root = Path.Combine(folder, "escape", "Content");
            TestPackFixture.Install(root);
            using var manager = new ContentEditorModManagerController(
                view.ModManager,
                root,
                () => Array.Empty<string>(),
                view.ShowPackageAction,
                () => { }
            );
            if (!editing)
                view.ShowProjects();
            var previous = view.GetComponentsInChildren<Transform>()
                .Single(item => item.name == (editing ? "ProjectWorkspace" : "Welcome"));
            view.SetWorkspaceNavigation(
                library ? ContentEditorPage.Library : ContentEditorPage.Browse
            );
            manager.Show(library, refresh: false);
            Assert.That(previous.gameObject.activeInHierarchy, Is.False);

            view.TryCancel();

            Assert.That(previous.gameObject.activeInHierarchy, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ZoomContent_ModPageIsSelected_PreservesPageAndOpenProjectDraft(bool library)
        {
            ContentEditorPage page = library ? ContentEditorPage.Library : ContentEditorPage.Browse;
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            view.ShowField(officer.GetField("EncyclopediaDescription"), null);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(item => item.Field?.MemberName == "EncyclopediaDescription");
            TMP_InputField input = field.GetComponentInChildren<TMP_InputField>();
            input.SetTextWithoutNotify("Uncommitted project draft");
            view.SetWorkspaceNavigation(page);
            view.ModManager.Show();
            view.ModManager.RenderRows(Array.Empty<ContentEditorModEntry>(), library, 0, true);

            view.ZoomContent(-0.1f);

            Assert.That(view.ModManager.gameObject.activeSelf, Is.True);
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text == page.ToString()),
                Is.True
            );
            view.ShowProjects();
            view.EditCurrentProject();
            Assert.That(view.ModManager.gameObject.activeSelf, Is.False);
            Assert.That(input.gameObject.activeInHierarchy, Is.True);
            Assert.That(input.text, Is.EqualTo("Uncommitted project draft"));
        }

        [TestCase(true, 1.5f)]
        [TestCase(true, 1.75f)]
        [TestCase(false, 1.5f)]
        [TestCase(false, 1.75f)]
        public void ZoomContent_NarrowPackagePage_KeepsTheScrollbarOnScreen(
            bool library,
            float zoom
        )
        {
            RectTransform root = (RectTransform)view.transform;
            root.sizeDelta = new Vector2(1610, 895);
            ContentEditorModEntry[] entries = Enumerable
                .Range(1, 8)
                .Select(index => new ContentEditorModEntry(
                    new ThunderstorePackage
                    {
                        name = "Example" + index,
                        full_name = "Author-Example" + index,
                        owner = "Author",
                        versions = new[]
                        {
                            new ThunderstorePackageVersion { version_number = "1.0.0" },
                        },
                    },
                    null
                ))
                .ToArray();
            view.SetWorkspaceNavigation(
                library ? ContentEditorPage.Library : ContentEditorPage.Browse
            );
            view.ModManager.Show();
            view.ModManager.RenderRows(entries, library, entries.Length, true);

            view.ZoomContent(
                zoom - view.GetComponentInChildren<ContentEditorWorkbenchLayout>(true).Zoom
            );
            Canvas.ForceUpdateCanvases();

            ScrollAreaLayout list = view
                .ModManager.GetComponentsInChildren<ScrollAreaLayout>()
                .Single(area => area.name == "Packages");
            RectTransform bar = (RectTransform)list.GetComponentInChildren<Scrollbar>().transform;
            Vector3[] corners = new Vector3[4];
            bar.GetWorldCorners(corners);
            Assert.That(
                root.InverseTransformPoint(corners[2]).x,
                Is.LessThanOrEqualTo(root.rect.xMax + 0.01f)
            );
        }

        [Test]
        public void RenderRows_ThumbsUpClicked_OpensListingWithoutSelectingCard()
        {
            const string listing = "https://thunderstore.io/c/rebellion2/p/Test/Command_Pack/";
            ContentEditorModEntry entry = new(
                new ThunderstorePackage
                {
                    name = "Command_Pack",
                    full_name = "Test-Command_Pack",
                    owner = "Test",
                    package_url = listing,
                    rating_score = 3,
                    versions = new[]
                    {
                        new ThunderstorePackageVersion { version_number = "1.0.0" },
                    },
                },
                null
            );
            view.SetWorkspaceNavigation(ContentEditorPage.Browse);
            view.ModManager.Show();
            view.ModManager.RenderRows(new[] { entry }, false, 1, true);
            ContentEditorModCardView card = view
                .ModManager.GetComponentsInChildren<ContentEditorModCardView>()
                .Single(row => row.Entry == entry);
            Button like = card.GetComponentsInChildren<Button>()
                .Single(button => button.name == "LikeOnThunderstore");
            string url = null;
            string selected = null;
            view.ModManager.CardListingRequested += value => url = value;
            view.ModManager.SelectionChanged += value => selected = value;

            like.onClick.Invoke();

            Assert.That(url, Is.EqualTo(listing));
            Assert.That(selected, Is.Null);
            Assert.That(like.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Like"));
            Assert.That(
                card.GetComponentsInChildren<TMP_Text>()
                    .Single(text => text.name == "Popularity")
                    .text,
                Does.Contain("3 likes")
            );
        }

        [Test]
        public void RenderRows_ThumbsUpClickedTwice_OpensOneListing()
        {
            ContentEditorModEntry entry = new(
                new ThunderstorePackage
                {
                    name = "Pack",
                    full_name = "Test-Pack",
                    package_url = "https://thunderstore.io/c/rebellion2/p/Test/Pack/",
                    versions = new[]
                    {
                        new ThunderstorePackageVersion { version_number = "1.0.0" },
                    },
                },
                null
            );
            view.SetWorkspaceNavigation(ContentEditorPage.Browse);
            view.ModManager.Show();
            view.ModManager.RenderRows(new[] { entry }, false, 1, true);
            Button like = view
                .ModManager.GetComponentsInChildren<Button>()
                .Single(button => button.name == "LikeOnThunderstore");
            int opened = 0;
            view.ModManager.CardListingRequested += _ => opened++;

            like.onClick.Invoke();
            like.onClick.Invoke();

            Assert.That(opened, Is.EqualTo(1));
        }

        [Test]
        public void Render_ManyCategories_SelectsMultipleKeysWithoutClosingDropdown()
        {
            view.SetWorkspaceNavigation(ContentEditorPage.Browse);
            view.ModManager.Show();
            view.ModManager.RenderRows(Array.Empty<ContentEditorModEntry>(), false, 0, true);
            view.ModManager.GetComponentsInChildren<Button>()
                .Single(button => button.name == "filterButton")
                .onClick.Invoke();
            MultiSelectDropdown picker = view
                .ModManager.GetComponentsInChildren<MultiSelectDropdown>()
                .Single(item => item.name == "IncludeCategories");
            var choices = Enumerable
                .Range(0, 40)
                .ToDictionary(index => "key-" + index, index => "Category " + index.ToString("D2"));
            string[] selected = null;
            picker.Changed += () => selected = picker.SelectedValues.ToArray();
            picker.SetOptions(choices, "Any category");
            picker.GetComponent<Button>().onClick.Invoke();
            Toggle[] options = picker.GetComponentsInChildren<Toggle>();

            options[1].isOn = true;
            options[35].isOn = true;

            CollectionAssert.AreEquivalent(new[] { "key-1", "key-35" }, selected);
            Assert.That(picker.IsExpanded, Is.True);
        }

        [Test]
        public void Show_PublishingPackageWithUnderscores_PreviewsDisplayNameAndReviewsExactName()
        {
            var publishing = OpenPublishingDraft();
            publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "PublishingPackageName")
                .text = "Northern_Front";
            var title = publishing
                .GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "PreviewName");
            Assert.That(title.text, Is.EqualTo("Northern Front"));

            publishing
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ReviewStep")
                .onClick.Invoke();

            var packageName = publishing
                .GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "PackageName");
            Assert.That(packageName.text, Is.EqualTo("Northern_Front"));
            Assert.That(title.gameObject.activeInHierarchy, Is.False);
        }

        [Test]
        public void Show_ManyPublishingDependencies_KeepsLastRequirementReachable()
        {
            var publishing = OpenPublishingDraft();
            var packages = Enumerable.Range(1, 50).Select(i => $"Team-Pack_{i}-1.0.0").ToArray();
            publishing.Dependencies.Show(packages);
            publishing
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ReviewStep")
                .onClick.Invoke();
            var area = publishing
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(layout => layout.name == "ReleaseDetails")
                .ScrollArea;
            var requirements = area.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "RequiredPackages");

            area.RevealContentRect(area.ContentRoot.rect.height, 0);
            Canvas.ForceUpdateCanvases();
            requirements.ForceMeshUpdate();
            var last = requirements.textInfo.characterInfo[
                requirements.textInfo.characterCount - 1
            ];
            var point = area.ViewportRoot.InverseTransformPoint(
                requirements.transform.TransformPoint(last.bottomRight)
            );
            Assert.That(requirements.text, Does.EndWith(packages.Last()));
            Assert.That(area.ViewportRoot.rect.Contains(point), Is.True);
        }

        [TestCase(null, true)]
        [TestCase("Team-Base-2.0.0", true)]
        [TestCase("Team-Base-3.0.0", false)]
        [TestCase("Team-Bundle-1.0.0", false)]
        public void Show_PackSuppliedByCommunityRelease_IdentifiesMissingDownload(
            string selection,
            bool missing
        )
        {
            var publishing = OpenPublishingDraft();
            var settings = publishing.ReadSettings();
            settings.Dependencies = selection;
            publishing.Hide();
            var basePack = TestContent.Pack.Definition;
            var receipt = new InstalledModPackage
            {
                PackageID = "Team-Base",
                Version = "3.0.0",
                Content = new[]
                {
                    new InstalledModContent
                    {
                        IsPack = true,
                        ID = basePack.ID,
                        Version = basePack.Version,
                    },
                },
            };
            publishing.Dependencies.SetCatalog(
                new[]
                {
                    new ThunderstorePackage
                    {
                        name = "Bundle",
                        full_name = "Team-Bundle",
                        owner = "Team",
                        versions = new[]
                        {
                            new ThunderstorePackageVersion
                            {
                                version_number = "1.0.0",
                                dependencies = new[] { receipt.ReleaseID },
                            },
                        },
                    },
                }
            );
            publishing.Show(project, settings, new[] { receipt });
            publishing.SetIcon(settings.IconPath, File.ReadAllBytes(settings.IconPath));
            publishing
                .GetComponentsInChildren<Button>()
                .Single(item => item.name == "ReviewStep")
                .onClick.Invoke();

            string requirement = publishing
                .GetComponentsInChildren<TMP_Text>()
                .Single(item => item.name == "GamePack")
                .text;
            Assert.That(requirement, Does.Contain($"{basePack.ID} v{basePack.Version}"));
            Assert.That(requirement.Contains("Team-Base-3.0.0"), Is.EqualTo(missing));
            CollectionAssert.AreEqual(settings.GetDependencies(), publishing.Dependencies.Read());
        }

        [Test]
        public void Show_SavedPublishingVersion_ReopensIndependentlyOfProjectVersion()
        {
            var publishing = OpenPublishingDraft();
            var original = project.Version;
            publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "PublishingVersion")
                .text = "5.4.3";
            ContentEditorPublishingStorage.Save(project, publishing.ReadSettings());
            publishing.Hide();

            publishing.Show(project, ContentEditorPublishingStorage.Load(project));

            Assert.That(publishing.ReleaseVersion, Is.EqualTo("5.4.3"));
            Assert.That(project.Version, Is.EqualTo(original));
        }

        [Test]
        public void Show_LegacyPublishingDraft_StartsAtProjectVersion()
        {
            var settings = JsonUtility.FromJson<ContentEditorPublishingSettings>("{}");
            view.Publishing.Show(project, settings);

            Assert.That(view.Publishing.ReleaseVersion, Is.EqualTo(project.Version));
        }

        [TestCase("ListingStep")]
        [TestCase("ReleaseStep")]
        [TestCase("ReviewStep")]
        public void Show_PublishingStage_AllowsEditingVersion(string step)
        {
            var publishing = OpenPublishingDraft();
            var button = publishing
                .GetComponentsInChildren<Button>()
                .Single(item => item.name == step);
            if (button.interactable)
                button.onClick.Invoke();
            Assert.That(button.interactable, Is.False);
            var version = publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "PublishingVersion");
            Assert.That(version.IsInteractable() && !version.readOnly, Is.True);
            version.text = "2.3.4";
            Assert.That(publishing.ReleaseVersion, Is.EqualTo("2.3.4"));
        }

        [Test]
        public void Show_PublishingWithSavedZoom_ScalesPanel()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(2400, 1500);
            view.ApplySettings(new ContentEditorSettings { Zoom = 1.5f });
            var publishing = OpenPublishingDraft();
            var panel = publishing.transform.Find("Panel");
            Assert.That(panel.localScale.x, Is.EqualTo(1.5f).Within(.01f));
        }

        [Test]
        public void HandleKeyboardShortcut_PublishingOpen_ZoomsPanel()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(2400, 1500);
            var panel = OpenPublishingDraft().transform.Find("Panel");
            float before = panel.localScale.x;
            view.HandleKeyboardShortcut(
                new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Plus,
                    control = true,
                }
            );
            Assert.That(panel.localScale.x, Is.GreaterThan(before));
        }

        [TestCase("PublishingVersion", "3.4.5")]
        [TestCase("PublishingPackageName", "Another")]
        [TestCase("PublishingTeam", "Other")]
        public void SetPackagePage_ChangingReleaseAfterUploadFailure_OpensCommunity(
            string field,
            string value
        )
        {
            var publishing = OpenPublishingDraft();
            publishing.RenderConnection(new[] { "Original", "Other" });
            var buttons = publishing.GetComponentsInChildren<Button>(true);
            buttons.Single(b => b.name == "ReviewStep").onClick.Invoke();
            publishing.SetBusy(true);
            publishing.SetPackagePage("https://example.com/release");
            publishing.ShowStatus("Upload failed", true);
            publishing.SetBusy(false);
            if (field == "PublishingTeam")
                publishing
                    .GetComponentsInChildren<TMP_Dropdown>(true)
                    .Single(f => f.name == field)
                    .value = 1;
            else
                publishing
                    .GetComponentsInChildren<TMP_InputField>(true)
                    .Single(f => f.name == field)
                    .text = value;

            string url = "unopened";
            publishing.CommunityRequested += page => url = page;
            var open = buttons.Single(b => b.name == "OpenThunderstore");
            open.onClick.Invoke();
            Assert.That(url, Is.Null);
            Assert.That(
                open.GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Open Thunderstore")
            );
        }

        [Test]
        public void SetPackagePage_ChangingDescription_PreservesSubmissionLink()
        {
            var publishing = OpenPublishingDraft();
            const string page = "https://example.com/release";
            publishing.SetPackagePage(page);
            publishing
                .GetComponentsInChildren<TMP_InputField>(true)
                .Single(f => f.name == "PublishingDescription")
                .text = "Changed description";
            string url = null;
            publishing.CommunityRequested += target => url = target;
            publishing
                .GetComponentsInChildren<Button>(true)
                .Single(b => b.name == "OpenThunderstore")
                .onClick.Invoke();
            Assert.That(url, Is.EqualTo(page));
        }

        [Test]
        public void ShowDuplicateVersion_EditingVersion_ClearsOldWarning()
        {
            var publishing = OpenPublishingDraft();
            publishing
                .GetComponentsInChildren<Button>()
                .Single(b => b.name == "ReviewStep")
                .onClick.Invoke();
            var version = publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "PublishingVersion");
            version.text = "1.0.1";
            publishing.SetBusy(true);
            publishing.ShowDuplicateVersion(version.text);
            publishing.SetBusy(false);

            version.text = "1.0.2";

            Assert.That(
                publishing
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.name == "PublishingStatus" && label.text.Contains("1.0.1")),
                Is.False
            );
        }

        [Test]
        public void ShowDuplicateVersion_ChangingTeam_ClearsOldWarning()
        {
            var publishing = OpenPublishingDraft();
            publishing.RenderConnection(new[] { "Original", "Other" });
            publishing
                .GetComponentsInChildren<Button>()
                .Single(b => b.name == "ReviewStep")
                .onClick.Invoke();
            publishing.ShowDuplicateVersion(publishing.ReleaseVersion);

            publishing
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(field => field.name == "PublishingTeam")
                .value = 1;

            Assert.That(
                publishing
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.name == "PublishingStatus" && label.text.Contains("already published")
                    ),
                Is.False
            );
        }

        [Test]
        public void ShowDuplicateVersion_ReplacedByAnotherError_PreservesNewErrorOnEdit()
        {
            var publishing = OpenPublishingDraft();
            publishing.ShowDuplicateVersion(publishing.ReleaseVersion);
            publishing.ShowStatus("Connection failed.", true);

            publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "PublishingVersion")
                .text = "2.0.0";

            Assert.That(
                publishing
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "PublishingStatus")
                    .text,
                Is.EqualTo("Connection failed.")
            );
        }

        [Test]
        public void ShowDuplicateVersion_ChangedOnReview_RetriesWithEditedVersion()
        {
            var publishing = OpenPublishingDraft();
            publishing.RenderConnection(new[] { "Original" });
            var buttons = publishing.GetComponentsInChildren<Button>();
            buttons.Single(button => button.name == "ReviewStep").onClick.Invoke();
            string requested = null;
            publishing.PublishRequested += () => requested = publishing.ReleaseVersion;
            publishing.SetBusy(true);
            publishing.ShowDuplicateVersion(publishing.ReleaseVersion);
            publishing.SetBusy(false);

            publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "PublishingVersion")
                .text = "1.0.2";
            buttons.Single(button => button.name == "ContinuePublishing").onClick.Invoke();

            Assert.That(requested, Is.EqualTo("1.0.2"));
        }

        [Test]
        public void ShowDuplicateVersion_PublishedRelease_KeepsVersionEditableWithDraftIntact()
        {
            var publishing = view.Publishing;
            publishing.Show(
                project,
                new ContentEditorPublishingSettings { Changelog = "Release notes" }
            );
            var version = publishing
                .GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "PublishingVersion");
            version.text = "1.0.1";
            publishing.SetBusy(true);

            publishing.ShowDuplicateVersion(version.text);
            publishing.SetBusy(false);

            Assert.That(version.isActiveAndEnabled && version.interactable, Is.True);
            Assert.That(publishing.ReadSettings().Changelog, Is.EqualTo("Release notes"));
            Assert.That(
                publishing
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "PublishingStatus")
                    .text,
                Does.Contain("1.0.1 is already published")
            );
        }

        [Test]
        public void ShowPublishedRelease_ConfirmedVersion_ClosesFormAndShowsSuccessNotice()
        {
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            view.Publishing.SetBusy(true);

            view.ShowPublishedRelease(
                "Published Team/Example v1.2.3.",
                () => { },
                Array.Empty<string>()
            );
            view.Publishing.SetBusy(false);

            Assert.That(view.Publishing.IsOpen, Is.False);
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.transform.parent.name == "Notification"
                        && label.text.Contains("Team/Example v1.2.3")
                    ),
                Is.True
            );
        }

        [Test]
        public void ShowPublishedRelease_ViewReleaseSelected_OpensConfirmedPage()
        {
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            bool opened = false;
            view.ShowPublishedRelease(
                "Published Team/Example v1.2.3.",
                () => opened = true,
                Array.Empty<string>()
            );

            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "View release")
                .onClick.Invoke();

            Assert.That(opened, Is.True);
        }

        [TestCase("ContinuePublishing")]
        [TestCase("ReleaseStep")]
        [TestCase("ReviewStep")]
        public void Show_PublishingDraftHasMissingRequirements_PreventsForwardNavigation(
            string buttonName
        )
        {
            view.Publishing.Show(project, new ContentEditorPublishingSettings());
            Button advance = view
                .Publishing.GetComponentsInChildren<Button>()
                .Single(button => button.name == buttonName);

            advance.onClick.Invoke();

            Assert.That(
                view.Publishing.GetComponentsInChildren<TMP_InputField>()
                    .Any(input => input.name == "PublishingPackageName"),
                Is.True
            );
            Assert.That(
                view.Publishing.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "PublishingStatus")
                    .text,
                Does.Contain("Package name")
            );
        }

        [Test]
        public void Show_UnfinishedPublishingDraft_ReopensSavedFieldsWithoutRequiringReleaseValidity()
        {
            var settings = new ContentEditorPublishingSettings
            {
                PackageName = "",
                Description = "An unfinished listing",
                Readme = "Notes in progress",
                Dependencies = "Example-Required-1.2.3",
                TeamName = "ExampleTeam",
            };
            ContentEditorPublishingStorage.Save(project, settings);
            view.Publishing.Show(project, ContentEditorPublishingStorage.Load(project));
            view
                .Publishing.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "PublishingDescription")
                .text = "Edited unfinished listing";
            ContentEditorPublishingStorage.Save(project, view.Publishing.ReadSettings());
            view.Publishing.Hide();

            view.Publishing.Show(project, ContentEditorPublishingStorage.Load(project));

            ContentEditorPublishingSettings reopened = view.Publishing.ReadSettings();
            Assert.That(reopened.PackageName, Is.Empty);
            Assert.That(reopened.Description, Is.EqualTo("Edited unfinished listing"));
            Assert.That(reopened.Readme, Is.EqualTo("Notes in progress"));
            CollectionAssert.AreEqual(
                new[] { "Example-Required-1.2.3" },
                reopened.GetDependencies()
            );
            Assert.That(reopened.TeamName, Is.EqualTo("ExampleTeam"));
        }

        [Test]
        public void Render_ChangingSearch_ReusesTheCurrentNavigationTree()
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(field => field.name == "Search");
            search.SetTextWithoutNotify(officer.ID[..^1]);
            search.onValueChanged.Invoke(search.text);
            ContentEditorTreeNode entry = view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Single(row => row.Node?.Record?.Element == officer.Element)
                .Node;

            search.SetTextWithoutNotify(officer.ID);
            search.onValueChanged.Invoke(search.text);

            Assert.AreSame(
                entry,
                view.GetComponentsInChildren<ContentEditorRecordRowView>()
                    .Single(row => row.Node?.Record?.Element == officer.Element)
                    .Node
            );
        }

        [Test]
        public void DiscardCurrentProject_MissingBasePack_RebindsTheComponentsTab()
        {
            project = ContentEditorTestData.CreateProject(Path.Combine(folder, "missing-base"));
            Directory.CreateDirectory(Path.Combine(project.ContentRootPath, "Packs"));
            workspace.RenderProject(project, assets);
            ContentPackEditorRecord ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            SelectRecord(ship);

            GameObject host = new("Inactive content editor controller");
            host.SetActive(false);
            ContentPackEditorController controller =
                host.AddComponent<ContentPackEditorController>();
            FieldInfo[] fields = new[] { "project", "workspace", "assets", "view" }
                .Select(name =>
                    typeof(ContentPackEditorController).GetField(
                        name,
                        BindingFlags.Instance | BindingFlags.NonPublic
                    )
                )
                .ToArray();
            try
            {
                fields[0].SetValue(controller, project);
                fields[1].SetValue(controller, workspace);
                fields[2].SetValue(controller, assets);
                fields[3].SetValue(controller, view);
                MethodInfo method = typeof(ContentPackEditorController).GetMethod(
                    "DiscardCurrentProject",
                    BindingFlags.Instance | BindingFlags.NonPublic
                );
                var discard =
                    (Action<Action, bool>)
                        method.CreateDelegate(typeof(Action<Action, bool>), controller);
                Assert.Throws<ContentPackNotFoundException>(() => discard(() => { }, false));
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ComponentsTab")
                    .onClick.Invoke();

                Assert.IsTrue(
                    view.GetComponentsInChildren<Button>()
                        .Any(button => button.name == "AddShipComponent")
                );
            }
            finally
            {
                foreach (FieldInfo field in fields)
                    field?.SetValue(controller, null);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [TestCase("CapitalShip")]
        [TestCase("Starfighter")]
        public void Render_NoComponents_ShowsTheAddActionForBothShipTypes(string kind)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == kind);
            unit.ShipComponents?.Remove();
            unit.Element.Element("Model")?.Remove();
            SelectRecord(unit);
            Button tab = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ComponentsTab");
            Assert.IsTrue(tab.gameObject.activeInHierarchy);
            tab.onClick.Invoke();
            Assert.That(view.GetComponentsInChildren<ContentEditorComponentRowView>(), Is.Empty);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddShipComponent")
                .onClick.Invoke();
            view.GetComponentsInChildren<ContextMenuCommandView>()
                .Single(command => command.GetComponentInChildren<TMP_Text>().text == "Hardpoint")
                .OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            Assert.That(
                view.GetComponentsInChildren<ContentEditorComponentRowView>(),
                Has.Length.EqualTo(1)
            );
            Assert.That(
                view.GetComponentInChildren<ContentEditorFormView>().ComponentSelection.Index,
                Is.Zero
            );
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ChangeModel")
                .onClick.Invoke();
            Assert.IsTrue(
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ModelTab")
                    .transform.Find("Selection")
                    .gameObject.activeSelf
            );
        }

        [Test]
        public void SelectPage_PackSettings_SelectsOnlyItsOwnRow()
        {
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "CollapseAll")
                .onClick.Invoke();
            ContentEditorRecordRowView pack =
                view.GetComponentsInChildren<ContentEditorRecordRowView>()
                    .Single(row => row.Node.Caption == "Pack settings");

            pack.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );

            string[] selected = view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Where(row => row.GetComponent<RawImage>().color.a > 0)
                .Select(row => row.Node.Caption)
                .ToArray();
            Assert.That(selected, Is.EqualTo(new[] { "Pack settings" }));
        }

        [Test]
        public void ShowField_PackDisplayName_OpensPackSettings()
        {
            ContentPackEditorRecord manifest = project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Pack settings")
                .DocumentRecord;

            view.ShowField(
                manifest.GetField(nameof(ContentPackDefinition.DisplayName)),
                "Enter a name."
            );

            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "RecordName")
                    .text,
                Is.EqualTo("Pack settings")
            );
        }

        [Test]
        public void Render_CutscenesTabOnPackSettings_ShowsBothStartupVideoSlots()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("category/Pack settings"));
            Button tab = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "CutscenesTab");
            tab.onClick.Invoke();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(ContentPackDefinition.StartupIntroVideoPath),
                    nameof(ContentPackDefinition.OpeningCrawlVideoPath),
                },
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Select(row => row.Field.MemberName)
            );
        }

        [TestCase("Alliance")]
        [TestCase("Empire")]
        public void Render_CutscenesTabOnFaction_ShowsItsFourCampaignVideoSlots(string faction)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            ContentEditorTreeNode page = navigation.Find("factions/" + faction);
            ContentPackEditorRecord theme = page.RelatedRecords.Single(record =>
                record.Kind == nameof(FactionTheme)
            );
            SelectPage(page);
            Button tab = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "CutscenesTab");
            tab.onClick.Invoke();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(FactionTheme.IntroCutscenePath),
                    nameof(FactionTheme.VictoryCutscenePath),
                    nameof(FactionTheme.DefeatCutscenePath),
                    nameof(FactionTheme.HeadquartersDestroyedCutscenePath),
                },
                view.GetComponentsInChildren<ContentEditorFieldView>()
                    .Where(row =>
                        row.Field.Record.Key == theme.Key
                        && row.Field.MediaType == ContentPackEditorMediaType.Video
                    )
                    .Select(row => row.Field.MemberName)
            );
        }

        [TestCase(900, 1)]
        [TestCase(1200, 2)]
        [TestCase(1600, 3)]
        [TestCase(2200, 4)]
        public void Render_FactionCutscenes_FitsMorePreviewsAcrossWiderWindows(
            int width,
            int expectedColumns
        )
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(width, 900);
            Canvas.ForceUpdateCanvases();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("factions/Alliance"));
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "CutscenesTab")
                .onClick.Invoke();
            Canvas.ForceUpdateCanvases();

            RawImage[] previews = view.GetComponentsInChildren<RawImage>()
                .Where(image => image.name.StartsWith("ArticleImageTemplate-VideoStill-"))
                .ToArray();
            Assert.AreEqual(4, previews.Length);
            Assert.AreEqual(
                expectedColumns,
                previews
                    .Select(image => UILayout.GetSourceRect(image.rectTransform).x)
                    .Distinct()
                    .Count()
            );
            foreach (RawImage preview in previews)
            {
                RectInt bounds = UILayout.GetSourceRect(preview.rectTransform);
                RectTransform content = (RectTransform)preview.transform.parent;
                Assert.GreaterOrEqual(bounds.xMin, 0);
                Assert.LessOrEqual(bounds.xMax, content.rect.width);
            }
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_SelectingStartupPreviewResolution_RequestsTheBuiltInVideoAtThatSize()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("category/Pack settings"));
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "CutscenesTab")
                .onClick.Invoke();
            ContentEditorFieldView slot = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row =>
                    row.Field.MemberName == nameof(ContentPackDefinition.StartupIntroVideoPath)
                );
            (string Address, Vector2Int? Size) requested = default;
            view.PreviewRequested += (_, address, size) => requested = (address, size);

            TMP_Dropdown preview = slot.GetComponentInChildren<TMP_Dropdown>();
            string chosen = preview.options[1].text;
            preview.value = 1;

            Assert.AreEqual(ContentPackDefinition.DefaultStartupIntroVideoPath, requested.Address);
            Assert.IsTrue(requested.Size.HasValue);
            Assert.AreEqual(chosen, $"{requested.Size.Value.x} × {requested.Size.Value.y}");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConfirmShipArtworkCards_RespondingToConfirmation_AppliesOnlyWhenAccepted(
            bool accept
        )
        {
            var ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            int applications = 0;
            view.ConfirmShipArtworkCards(ship, "damage", () => applications++);
            var dialog = view.GetComponentInChildren<ActionDialogView>();
            Assert.IsTrue(
                dialog
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.Contains("every card for " + ship.Name))
            );
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text
                    == (accept ? "Apply to all cards" : "Cancel")
                )
                .onClick.Invoke();
            Assert.AreEqual(accept ? 1 : 0, applications);
        }

        [TestCase("InjuredImagePath")]
        [TestCase("CapturedOverlayImagePath")]
        [TestCase("InTransitImagePath")]
        [TestCase("InTransitSmallImagePath")]
        public void ConfirmOfficerStatusArtwork_Declined_KeepsTheImportedImageAndOtherAssignments(
            string member
        )
        {
            ContentPackEditorField source = ChangeOfficerStatusImage(member);
            string imported = source.Value;
            string[] assignments = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "Officer")
                .Select(record => record.GetField(member).Value)
                .ToArray();
            view.ConfirmOfficerStatusArtwork(
                source,
                assignments.Length,
                () => project.ApplyOfficerStatusArtwork(source)
            );

            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Cancel")
                .onClick.Invoke();

            Assert.AreEqual(imported, source.Value);
            CollectionAssert.AreEqual(
                assignments,
                project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == "Officer")
                    .Select(record => record.GetField(member).Value)
            );
        }

        [TestCase("InjuredImagePath")]
        [TestCase("CapturedOverlayImagePath")]
        [TestCase("InTransitImagePath")]
        [TestCase("InTransitSmallImagePath")]
        public void ConfirmOfficerStatusArtwork_Accepted_AppliesTheImportedImageToAllOfficers(
            string member
        )
        {
            ContentPackEditorField source = ChangeOfficerStatusImage(member);
            ContentPackEditorRecord[] officers = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "Officer")
                .ToArray();
            view.ConfirmOfficerStatusArtwork(
                source,
                officers.Length,
                () => project.ApplyOfficerStatusArtwork(source)
            );

            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Apply to all")
                .onClick.Invoke();

            Assert.IsTrue(officers.All(record => record.GetField(member).Value == source.Value));
        }

        [TestCase(EventModifiers.Control)]
        [TestCase(EventModifiers.Command)]
        public void HandleKeyboardShortcut_ValidatePackShortcut_RaisesValidateRequested(
            EventModifiers modifier
        )
        {
            int requests = 0;
            view.ValidateRequested += () => requests++;
            Event key = new Event
            {
                type = EventType.KeyDown,
                keyCode = KeyCode.V,
                modifiers = modifier | EventModifiers.Shift,
            };

            Assert.IsTrue(view.HandleKeyboardShortcut(key));
            Assert.AreEqual(1, requests);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryImportDroppedImage_ArtworkSlot_RoutesToTheDisplayedField(bool empty)
        {
            var (field, slot) = ShowArtworkSlot(empty);
            (string Record, string Member, string Path)? requested = null;

            DropImageOn(
                slot,
                (target, path) => requested = (target.Record.ID, target.MemberName, path)
            );

            Assert.That(requested, Is.EqualTo((field.Record.ID, field.MemberName, "dropped.png")));
        }

        [Test]
        public void TryImportDroppedImage_WithModalOpen_DoesNotRunImport()
        {
            var (_, slot) = ShowArtworkSlot(empty: true);
            view.RenderValidationResult("Pack validation", new[] { "Validation warning." });

            Assert.IsFalse(DropImageOn(slot, (_, _) => Assert.Fail("Imported through a modal.")));
        }

        [Test]
        public void TryImportDroppedImage_WhenFieldCommitIsRejected_DoesNotRunImport()
        {
            var officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            var field = officer.GetField("EncyclopediaImagePath");
            view.ShowField(field, null);
            var description = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(item => item.Field?.MemberName == "EncyclopediaDescription");
            description.Submitted += (_, _) => throw new ArgumentException("Rejected draft.");
            description
                .GetComponentInChildren<TMP_InputField>()
                .SetTextWithoutNotify("Pending edit.");
            var image = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(item => item.Field?.MemberName == field.MemberName);
            int imports = 0;

            DropImageOn(image.gameObject, (_, _) => imports++);

            Assert.That(description.HasRejectedDraft, Is.True);
            Assert.That(imports, Is.Zero);
        }

        [Test]
        public void ShowArtworkCuts_WithThreeOutputs_DisplaysEveryFullFrameBeforeApply()
        {
            var cuts = CreateArtworkCuts();
            int applications = 0;

            view.ShowArtworkCuts(cuts, new[] { true, true, true }, _ => applications++);
            Canvas.ForceUpdateCanvases();

            ImagePreviewView preview = view.GetComponentInChildren<ImagePreviewView>();
            RawImage[] artwork = preview
                .GetComponentsInChildren<RawImage>()
                .Where(image => image.name == "CutArtwork")
                .ToArray();
            CollectionAssert.AreEqual(
                cuts.Select(cut => cut.Item2),
                artwork.Select(image => image.texture)
            );
            Assert.IsTrue(artwork.All(image => image.uvRect == new Rect(0, 0, 1, 1)));
            Assert.AreEqual(0, applications);
            preview
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "UseArtwork")
                .onClick.Invoke();
            Assert.AreEqual(1, applications);
        }

        [Test]
        public void ShowArtworkCuts_UncheckedEncyclopedia_ExcludesItFromTheSave()
        {
            var cuts = CreateArtworkCuts();
            string[] savedMembers = null;
            view.ShowArtworkCuts(
                cuts,
                new[] { true, true, true },
                indices =>
                    savedMembers = indices.Select(index => cuts[index].Field.MemberName).ToArray()
            );
            ImagePreviewView preview = view.GetComponentInChildren<ImagePreviewView>();
            Toggle[] selections = preview.GetComponentsInChildren<Toggle>();

            Assert.That(selections.Length, Is.EqualTo(3));
            Assert.That(selections.All(toggle => toggle.isOn), Is.True);
            selections[0].isOn = false;
            preview
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "UseArtwork")
                .onClick.Invoke();

            CollectionAssert.AreEqual(
                new[] { "DisplayImagePath", "SmallDisplayImagePath" },
                savedMembers
            );
        }

        [Test]
        public void ShowArtworkCuts_PreviousChoice_PersistsAfterRefreshingTheImages()
        {
            bool[] selected = { true, true, true };
            view.ShowArtworkCuts(CreateArtworkCuts(), selected, _ => { });
            ImagePreviewView preview = view.GetComponentInChildren<ImagePreviewView>();
            preview.GetComponentsInChildren<Toggle>()[1].isOn = false;

            view.ShowArtworkCuts(CreateArtworkCuts(), selected, _ => { });

            CollectionAssert.AreEqual(
                new[] { true, false, true },
                preview.GetComponentsInChildren<Toggle>().Select(toggle => toggle.isOn)
            );
        }

        [Test]
        public void ShowArtworkCuts_NoCheckedCuts_DisablesSave()
        {
            view.ShowArtworkCuts(
                CreateArtworkCuts(),
                new[] { true, true, true },
                _ => Assert.Fail()
            );
            ImagePreviewView preview = view.GetComponentInChildren<ImagePreviewView>();
            foreach (Toggle choice in preview.GetComponentsInChildren<Toggle>())
                choice.isOn = false;

            Button save = preview
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "UseArtwork");

            Assert.IsFalse(save.interactable);
            save.onClick.Invoke();
        }

        [Test]
        public void ShowArtworkCuts_ShipEncyclopediaDrag_MovesArtworkOverAStationaryBackground()
        {
            var ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter");
            SelectRecord(ship);
            var background = new Texture2D(8, 4);
            try
            {
                view.ShowArtworkCuts(
                    new[] { (ship.GetField("EncyclopediaImagePath"), new Texture2D(8, 4)) },
                    new[] { true },
                    _ => { },
                    (_, _) => { },
                    encyclopediaBackground: background
                );
                Canvas.ForceUpdateCanvases();
                ImagePreviewView preview = view.GetComponentInChildren<ImagePreviewView>();
                RawImage[] layers = preview.GetComponentsInChildren<RawImage>();
                var backdrop = layers.Single(layer => layer.name == "CutBackground");
                var artwork = layers.Single(layer => layer.name == "CutArtwork");
                Vector2 backdropOrigin = backdrop.rectTransform.anchoredPosition;
                Vector2 artworkOrigin = artwork.rectTransform.anchoredPosition;
                Vector2 start = RectTransformUtility.WorldToScreenPoint(
                    null,
                    artwork.rectTransform.TransformPoint(artwork.rectTransform.rect.center)
                );
                var drag = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    pressPosition = start,
                    position = start + new Vector2(20, 0),
                };

                preview.OnBeginDrag(drag);
                preview.OnDrag(drag);

                Assert.That(backdrop.texture, Is.SameAs(background));
                Assert.That(backdrop.rectTransform.anchoredPosition, Is.EqualTo(backdropOrigin));
                Assert.That(
                    artwork.rectTransform.anchoredPosition.x,
                    Is.GreaterThan(artworkOrigin.x)
                );
            }
            finally
            {
                view.GetComponentInChildren<ImagePreviewView>()?.TryCancel();
                UnityEngine.Object.DestroyImmediate(background);
            }
        }

        [Test]
        public void RenderValidationResult_NoWarnings_DoesNotOpenADialog()
        {
            view.RenderValidationResult(
                "Content pack validated successfully.",
                Array.Empty<string>()
            );

            Assert.IsFalse(
                view.GetComponentInChildren<ActionDialogView>(true).gameObject.activeSelf
            );
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>(),
                Has.Some.Matches<TMP_Text>(text =>
                    text.text == "Content pack validated successfully."
                )
            );
        }

        [Test]
        public void RenderValidationResult_MultipleWarnings_PresentsEachWarningAndCloses()
        {
            view.RenderValidationResult(
                "Content pack exported.",
                new[] { "First warning.", "Second warning." }
            );
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>(true);
            Assert.IsTrue(dialog.gameObject.activeSelf);
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>(),
                Has.Some.Matches<TMP_Text>(text => text.text == "First warning.")
            );

            Click(dialog, "Next");

            Assert.IsTrue(dialog.gameObject.activeSelf);
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>(),
                Has.Some.Matches<TMP_Text>(text => text.text == "Second warning.")
            );
            Click(dialog, "Close");
            Assert.IsFalse(dialog.gameObject.activeSelf);
        }

        [Test]
        public void RenderValidationResult_WarningDialog_CanBeDismissed()
        {
            view.RenderValidationResult(
                "Content pack validated.",
                new[] { "A legal restriction." }
            );
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>(true);

            Assert.IsTrue(dialog.TryCancel());

            Assert.IsFalse(dialog.gameObject.activeSelf);
        }

        [Test]
        public void RenderValidationErrors_FourIssues_ShowsEveryIssueInThreeRowViewport()
        {
            ContentPackEditorField[] fields = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.Take(2)
                .SelectMany(officer =>
                    new[] { officer.GetField("CurrentRank"), officer.GetField("DisplayName") }
                )
                .ToArray();
            ContentEditorValidationIssue[] issues = fields
                .Select(
                    (field, index) =>
                    {
                        return new ContentEditorValidationIssue(
                            new ArgumentException($"{field.MemberName}: Invalid {index}."),
                            field,
                            $"Invalid {index}."
                        );
                    }
                )
                .ToArray();

            view.RenderValidationErrors(issues);

            ContentEditorValidationIssueListView list =
                view.GetComponentInChildren<ContentEditorValidationIssueListView>(true);
            ContentEditorValidationIssueView[] rows =
                list.GetComponentsInChildren<ContentEditorValidationIssueView>();
            Assert.IsTrue(list.gameObject.activeSelf);
            Assert.AreEqual(4, rows.Length);
            Assert.AreEqual(216, ((RectTransform)list.transform).rect.height);
            Assert.AreEqual(
                216,
                list.GetComponentInChildren<ScrollAreaLayout>().ScrollArea.ViewportHeight
            );
            Assert.AreEqual(274, ((RectTransform)list.transform.parent).rect.height);
            Assert.Greater(
                list.GetComponentInChildren<ScrollAreaLayout>().ScrollArea.ViewportWidth,
                500
            );
            Assert.That(
                rows.Select(row => row.GetComponentInChildren<TMP_Text>().text),
                Is.EquivalentTo(issues.Select(issue => issue.Message))
            );
        }

        [Test]
        public void RenderStatus_AfterValidationErrors_HidesValidationControls()
        {
            ContentPackEditorField rank = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First()
                .GetField("CurrentRank");
            view.RenderValidationErrors(
                new[]
                {
                    new ContentEditorValidationIssue(
                        new ArgumentException("Current rank: Choose a listed value."),
                        rank,
                        "Choose a listed value."
                    ),
                    new ContentEditorValidationIssue(
                        new ArgumentException("Display name: Enter a name."),
                        rank.Record.GetField("DisplayName"),
                        "Enter a name."
                    ),
                }
            );

            view.RenderStatus("Content pack saved.", false);

            ContentEditorValidationIssueListView list =
                view.GetComponentInChildren<ContentEditorValidationIssueListView>(true);
            Button toggle = view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ToggleValidationErrors");
            Assert.IsFalse(list.gameObject.activeSelf);
            Assert.IsFalse(toggle.gameObject.activeSelf);
            Assert.IsTrue(list.transform.parent.gameObject.activeSelf);
        }

        [Test]
        public void RenderValidationErrors_SelectedIssue_RevealsFieldAndKeepsIssueListOpen()
        {
            GameObject eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EditModeEventSystem>();
            try
            {
                ContentPackEditorRecord officer = project
                    .GetCatalogs()
                    .First(catalog => catalog.Name == "Officers")
                    .Records.Last();
                ContentPackEditorField loyalty = officer.GetField("Loyalty");
                view.RenderValidationErrors(
                    new[]
                    {
                        new ContentEditorValidationIssue(
                            new ArgumentException("Loyalty: Choose a listed value."),
                            loyalty,
                            "Choose a listed value."
                        ),
                        new ContentEditorValidationIssue(
                            new ArgumentException("Display name: Enter a name."),
                            officer.GetField("DisplayName"),
                            "Enter a name."
                        ),
                    }
                );
                ContentEditorValidationIssueListView list =
                    view.GetComponentInChildren<ContentEditorValidationIssueListView>(true);

                Button link = list.GetComponentsInChildren<Button>()
                    .First(button => button.name == "OpenValidationIssue");
                Assert.AreEqual("Icon", link.targetGraphic.name);
                Assert.AreNotEqual(link.colors.normalColor, link.colors.highlightedColor);
                link.OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );

                ContentEditorFieldView field =
                    view.GetComponentsInChildren<ContentEditorFieldView>()
                        .Single(item => item.Field?.MemberName == "Loyalty");
                Assert.IsTrue(list.transform.parent.gameObject.activeSelf);
                Assert.IsTrue(list.gameObject.activeSelf);
                Assert.AreEqual(202, ((RectTransform)list.transform.parent).rect.height);
                Assert.IsTrue(field.HasError);
                Assert.AreEqual(
                    "Choose a listed value.",
                    field
                        .GetComponentsInChildren<TextMeshProUGUI>(true)
                        .Single(text => text.name == "Error")
                        .text
                );

                Button toggle = list
                    .transform.parent.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ToggleValidationErrors");
                Assert.AreEqual("Hide", toggle.GetComponentInChildren<TMP_Text>().text);
                toggle.onClick.Invoke();

                Assert.IsFalse(list.gameObject.activeSelf);
                Assert.AreEqual(58, ((RectTransform)list.transform.parent).rect.height);
                Assert.AreEqual("Show", toggle.GetComponentInChildren<TMP_Text>().text);
                toggle.onClick.Invoke();

                Assert.IsTrue(list.gameObject.activeSelf);
                Assert.AreEqual("Hide", toggle.GetComponentInChildren<TMP_Text>().text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(eventSystem);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderValidationErrors_SingleArtworkIssue_ShowsLinkedMessageInOneNotice(
            bool projectSaved
        )
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .First(item => item.Name == "Officers");
            XDocument document = XDocument.Parse(catalog.Document.Text);
            document
                .Root.Elements()
                .First()
                .SetElementValue("EncyclopediaImagePath", "unscoped/image.png");
            project.SetDocumentText(catalog.Document, document.ToString());
            workspace.RenderProject(project, assets);
            ContentPackEditorField artwork = project
                .GetCatalogs()
                .First(item => item.Name == "Officers")
                .Records.First()
                .GetField("EncyclopediaImagePath");
            ContentEditorValidationIssue issue = new ContentEditorValidationIssue(
                new ArgumentException("Artwork: Use a content-relative path."),
                artwork,
                "Use a content-relative path."
            );

            view.RenderValidationErrors(new[] { issue }, projectSaved);

            ContentEditorValidationIssueListView list =
                view.GetComponentInChildren<ContentEditorValidationIssueListView>(true);
            Transform notice = list.transform.parent;
            Button link = notice
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField");

            Assert.IsFalse(list.gameObject.activeSelf);
            Assert.IsFalse(
                notice
                    .GetComponentsInChildren<Button>()
                    .Any(button => button.name == "ToggleValidationErrors")
            );
            Assert.AreEqual(
                projectSaved ? $"Project saved.\n{issue.Message}" : issue.Message,
                notice.Find("Text").GetComponent<TMP_Text>().text
            );

            link.onClick.Invoke();

            Assert.IsTrue(notice.gameObject.activeSelf);
            ContentEditorFieldView field = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(item => item.Field?.MemberName == "EncyclopediaImagePath");
            Assert.IsTrue(field.HasError);
        }

        [Test]
        public void ShowField_XmlDraftDiscard_NavigatesToRequestedField()
        {
            ContentPackEditorRecord[] officers = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.Take(2)
                .ToArray();
            SelectRecord(officers[0]);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Tab3")
                .onClick.Invoke();
            TMP_InputField xml = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "AdvancedXml");
            xml.text += "\n<!-- Pending edit -->";

            view.ShowField(officers[1].GetField("Loyalty"), "Enter a number.");
            ActionDialogView confirmation = view.GetComponentInChildren<ActionDialogView>();
            confirmation
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Discard")
                .onClick.Invoke();

            Assert.AreEqual(
                officers[1].Name,
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "RecordName")
                    .text
            );
            ContentEditorFieldView loyalty = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.Field?.MemberName == "Loyalty");
            Assert.IsTrue(loyalty.HasError);
            Assert.AreEqual(
                "Enter a number.",
                loyalty
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Single(text => text.name == "Error")
                    .text
            );
        }

        /// <summary>
        /// Applies a different installed image before presenting the optional all-officer action.
        /// </summary>
        /// <param name="member">The status slot being changed.</param>
        /// <returns>The status field retaining its newly selected image.</returns>
        private ContentPackEditorField ChangeOfficerStatusImage(string member)
        {
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            ContentPackEditorField field = officer.GetField(member);
            project.SetField(field, officer.GetField("DisplayImagePath").Value);
            return field;
        }

        /// <summary>
        /// Opens a ship's artwork at the specified card size.
        /// </summary>
        /// <param name="size">The size button index.</param>
        private void ShowShipCard(int size)
        {
            SelectRecord(FindTestShip());
            view.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Artwork")
                .onClick.Invoke();
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "UnitArtworkSize" + size)
                .onClick.Invoke();
        }

        /// <summary>
        /// Opens a fighter with authored sprite lists in a scrollable model inspector.
        /// </summary>
        /// <returns>The level selector.</returns>
        private CollectionEditorView ShowFighterLevels()
        {
            OpenArtworkMod();
            ((RectTransform)view.transform).sizeDelta = new Vector2(1280, 720);
            view.ZoomContent(0.5f);
            var fighter = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.ID == "SFAL01");
            SelectRecord(fighter);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ModelTab")
                .onClick.Invoke();
            return view.GetComponentInChildren<CollectionEditorView>();
        }

        /// <summary>
        /// Removes the middle level and adds a more distant one, keeping the number of levels unchanged.
        /// </summary>
        /// <param name="sprites">The fighter's current sprite list.</param>
        /// <returns>The external revision of the fighter catalog.</returns>
        private static XDocument ReplaceMiddleLevel(ContentPackEditorField sprites)
        {
            var disk = XDocument.Parse(sprites.Document.Text);
            var fighter = disk.Descendants("Starfighter")
                .Single(item => item.Element("TypeID")?.Value == sprites.Record.ID);
            var levels = fighter.Descendants("LevelOfDetail").ToArray();
            var extra = new XElement(levels[1]);
            extra.Element("MaxScreenHeight").Value = "0.003";
            levels[1].Remove();
            levels.Last().AddAfterSelf(extra);
            return disk;
        }

        /// <summary>
        /// Loads a competing revision from the fixture's working folder and rebinds the editor.
        /// </summary>
        /// <param name="document">The document being replaced.</param>
        /// <param name="disk">The new contents of the file.</param>
        private void ReloadFromDisk(ContentPackEditorDocument document, XDocument disk)
        {
            Assert.That(document.TargetPath, Does.StartWith(folder + Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(document.TargetPath));
            disk.Save(document.TargetPath);
            ContentPackEditorStorage.ReloadDocument(project, document);
            workspace.RenderProject(project, assets);
        }

        /// <summary>
        /// Reloads a theme after a competing edit removes or duplicates the selected icon.
        /// </summary>
        /// <param name="duplicate">Whether the disk revision has two copies instead of none.</param>
        /// <param name="previewOnly">Whether to leave the picker hidden before loading the disk version.</param>
        /// <returns>The element picker after the reload.</returns>
        private TMP_Dropdown ReloadFleetIcon(bool duplicate, bool previewOnly = false)
        {
            if (previewOnly)
                ((RectTransform)view.transform).sizeDelta = new Vector2(900, 900);
            OpenInterface("Messages");
            var picker = InterfacePicker("InterfaceElement");
            picker.value = picker.options.FindIndex(item => item.text == "Fleet icon");
            var icon = VisibleField("ImagePath");
            var disk = XDocument.Parse(icon.Document.Text);
            var selected = disk.Descendants(nameof(MessageWindowIconTheme))
                .Single(item => item.Element("MessageType")?.Value == "Fleet");
            if (duplicate)
                selected.AddAfterSelf(new XElement(selected));
            else
                selected.Remove();
            ImportImage(icon);
            if (previewOnly)
            {
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "InterfacePane")
                    .onClick.Invoke();
                Assert.That(picker.gameObject.activeInHierarchy, Is.False);
            }

            ReloadFromDisk(icon.Document, disk);
            return picker;
        }

        /// <summary>
        /// Opens a themed interface in the editable mod.
        /// </summary>
        /// <param name="category">The window category.</param>
        private void OpenInterface(string category)
        {
            OpenArtworkMod();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find(ContentEditorContentSections.GetInterfacePageKey(category)));
        }

        /// <summary>
        /// Finds an interface toolbar control.
        /// </summary>
        /// <param name="name">The control name.</param>
        /// <returns>The matching dropdown.</returns>
        private TMP_Dropdown InterfacePicker(string name) =>
            view.GetComponentsInChildren<TMP_Dropdown>(true)
                .Single(control => control.name == name);

        /// <summary>
        /// Finds the active message filter.
        /// </summary>
        /// <returns>The message search box.</returns>
        private TMP_InputField MessageSearch() =>
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "MessageSearch");

        /// <summary>
        /// Resolves a starting message in the current document revision.
        /// </summary>
        /// <param name="index">The message index in the fixture.</param>
        /// <returns>The current title field.</returns>
        private ContentPackEditorField StartingMessageTitle(int index)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            return navigation
                .Find("factions/Alliance")
                .Fields.Where(field =>
                    field.MemberName == "Title" && field.Container.Name == "Message"
                )
                .ElementAt(index);
        }

        /// <summary>
        /// Opens the second starting message with an explicit illustration.
        /// </summary>
        /// <returns>The selected title field.</returns>
        private ContentPackEditorField ShowSecondMessage()
        {
            var title = StartingMessageTitle(1);
            var illustration = ContentPackEditorField.CreateOptional(
                title.Record,
                title.Container,
                "DisplayImagePath",
                typeof(string)
            );
            project.SetField(illustration, FirstOfficer().GetField("DisplayImagePath").Value);
            view.ShowField(title, null);
            return title;
        }

        /// <summary>
        /// Opens a mod with the full set of inherited media controls.
        /// </summary>
        private void OpenArtworkMod()
        {
            project = ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "artwork"),
                "artwork",
                "Artwork",
                "1.0.0",
                asMod: true
            );
            workspace.RenderProject(project, assets);
        }

        /// <summary>
        /// Reads the current binding after the form has rebuilt its controls.
        /// </summary>
        /// <param name="member">The image or list member.</param>
        /// <returns>The field that would receive the next upload.</returns>
        private ContentPackEditorField VisibleField(string member) =>
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field?.MemberName == member)
                .Field;

        /// <summary>
        /// Imports a fixture image and refreshes the project without a file picker.
        /// </summary>
        /// <param name="field">The destination currently displayed by the inspector.</param>
        private void ImportImage(ContentPackEditorField field)
        {
            string source = TestContent.Pack.FileResolver.ResolveFile(
                FirstOfficer().GetField("DisplayImagePath").Value,
                field.MediaExtensions
            );
            using (project.BeginEdit("Import artwork"))
            {
                string address = ContentPackEditorStorage.ImportAsset(project, source, field);
                if (field.IsList)
                    project.SetFieldValues(field, field.Values.Append(address));
                else
                    project.SetField(field, address);
            }
            workspace.RenderProject(project, assets);
        }

        /// <summary>
        /// Creates the three common previews for an officer's artwork.
        /// </summary>
        /// <returns>The output fields and their temporary textures.</returns>
        private (ContentPackEditorField Field, Texture2D Texture)[] CreateArtworkCuts()
        {
            var officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            SelectRecord(officer);
            return new[]
            {
                (officer.GetField("EncyclopediaImagePath"), new Texture2D(60, 30)),
                (officer.GetField("DisplayImagePath"), new Texture2D(30, 30)),
                (officer.GetField("SmallDisplayImagePath"), new Texture2D(40, 16)),
            };
        }

        /// <summary>
        /// Opens the officer's message image slot with the requested assignment.
        /// </summary>
        /// <param name="empty">Whether to clear the slot before opening the artwork page.</param>
        /// <returns>The image field and its drop surface.</returns>
        private (ContentPackEditorField Field, GameObject Slot) ShowArtworkSlot(bool empty)
        {
            var officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            var field = officer.GetField("MessageImagePath");
            if (empty)
                project.SetField(field, string.Empty);
            else
                Assert.IsFalse(string.IsNullOrWhiteSpace(field.Value));
            SelectRecord(officer);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Artwork")
                .onClick.Invoke();
            var slot = view.GetComponentsInChildren<RawImage>()
                .Single(image =>
                    image.name.EndsWith(
                        "-Output-MessageImagePath-Backing",
                        StringComparison.Ordinal
                    )
                )
                .gameObject;
            return (field, slot);
        }

        /// <summary>
        /// Clicks a visible semantic action in the warning dialog.
        /// </summary>
        /// <param name="dialog">The active warning dialog.</param>
        /// <param name="caption">The action's visible label.</param>
        private static void Click(ActionDialogView dialog, string caption) =>
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == caption)
                .onClick.Invoke();

        /// <summary>
        /// Samples the center of the rendered GLB surface for a visual regression check.
        /// </summary>
        /// <param name="source">The model's rendered surface.</param>
        /// <returns>The rendered pixels in the sampled region.</returns>
        private static Color32[] ReadModelPreviewPixels(RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            Texture2D texture = new(160, 160, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = source;
                texture.ReadPixels(
                    new Rect(source.width / 2 - 80, source.height / 2 - 80, 160, 160),
                    0,
                    0
                );
                return texture.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// Creates a working gameplay mod in the fixture's temporary directory.
        /// </summary>
        /// <returns>The editable project.</returns>
        private ContentPackEditorProject CreateGameplayMod() =>
            ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                Path.Combine(folder, "raid"),
                "raid",
                "Raid",
                "1.0.0",
                asMod: true
            );

        /// <summary>
        /// Finds a heading even when its menu is unavailable for the current project.
        /// </summary>
        /// <param name="name">The heading to locate.</param>
        /// <returns>The menu bar button.</returns>
        private Button MenuHeading(string name) =>
            view.GetComponentsInChildren<Button>(true)
                .Single(b => b.name == name && b.transform.parent.name == "MenuBar");

        /// <summary>
        /// Opens an officer defined inside the fixture's first event.
        /// </summary>
        private void SelectEventOfficer()
        {
            ContentPackEditorCatalog events = project
                .GetCatalogs()
                .First(catalog => catalog.CanAddEvent);
            XElement action = XElement.Parse(
                "<AddOfficer><Officer><TypeID>TEST_AGENT</TypeID><InstanceID>AGENT</InstanceID><RosterOrder>31</RosterOrder><DisplayName>Field agent</DisplayName><OwnerInstanceID>FNALL1</OwnerInstanceID></Officer></AddOfficer>"
            );
            events.Records.First().Element.Element("Actions").Add(action);
            view.RenderProject(project, assets);
            SelectRecord(new ContentPackEditorRecord(events, action.Element("Officer")));
        }
    }
}
