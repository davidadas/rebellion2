using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Tests.ContentEditor.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.EventScript
{
    [TestFixture]
    [Category("Integration")]
    [Category("RequiresMedia")]
    public sealed class ContentEventEditorViewTests : ContentEditorViewTestBase
    {
        private ContentEventEditorView Editor =>
            view.GetComponentInChildren<ContentEventEditorView>();

        private TMP_InputField XmlInput =>
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "AdvancedXml");

        [TestCase("SendMessage", "Sends a campaign message to the faction you choose.")]
        [TestCase("IsCaptured", "Checks whether the officer is being held prisoner.")]
        [TestCase("Activation", "Picks a random tick between the limits you set.")]
        public void Show_BlockSelected_DescribesItsBehavior(string block, string description)
        {
            OpenEvent();
            Click("CanvasExpandAll");

            ClickBlock(block);

            Assert.That(
                Editor
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "BlockDescription")
                    .text,
                Does.StartWith(description)
            );
        }

        [Test]
        public void Show_BlockSelected_AlignsDescriptionDirectlyBelowTitle()
        {
            OpenEvent();
            ClickBlock("SendMessage");
            Canvas.ForceUpdateCanvases();

            TMP_Text[] labels = Editor.GetComponentsInChildren<TMP_Text>();
            TMP_Text title = labels.Single(label => label.name == "InspectorTitle");
            TMP_Text description = labels.Single(label => label.name == "BlockDescription");
            RectTransform fields = Editor
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(scroll => scroll.name == "BlockFields")
                .GetComponent<RectTransform>();
            Assert.That(description.transform.parent, Is.SameAs(title.transform.parent));
            Assert.That(description.alignment, Is.EqualTo(TextAlignmentOptions.TopLeft));
            Assert.That(
                description.rectTransform.offsetMin.x + description.margin.x,
                Is.EqualTo(title.rectTransform.offsetMin.x + title.margin.x)
            );
            Assert.That(
                description.rectTransform.offsetMax.y,
                Is.EqualTo(title.rectTransform.offsetMin.y)
            );
            Assert.That(fields.offsetMax.y, Is.LessThan(description.rectTransform.offsetMin.y));
        }

        [Test]
        public void Show_UnconnectedActionSelected_DescribesTheAction()
        {
            OpenEvent();

            DropBlock("CreateOffMapLocation");

            Assert.That(
                Editor
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "BlockDescription")
                    .text,
                Is.EqualTo("Creates a named place outside the campaign map.")
            );
        }

        [Test]
        public void Show_EventSelected_DisplaysTheSharedGeneralAndAdvancedTabs()
        {
            OpenEvent();

            Assert.That(
                view.GetComponentsInChildren<Button>()
                    .Where(button => button.transform.parent.name == "InspectorTabs")
                    .Select(button => button.GetComponentInChildren<TMP_Text>().text),
                Is.EqualTo(new[] { "General", "Advanced" })
            );
        }

        [Test]
        public void Show_CanvasBackgroundClicked_ShowsTheEventFields()
        {
            ContentPackEditorRecord record = OpenEvent();
            ClickBlock("SendMessage");
            var canvas = Editor.GetComponentInChildren<ContentEventCanvasView>();

            canvas.OnPointerClick(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerCurrentRaycast = new RaycastResult { gameObject = canvas.gameObject },
                }
            );

            Assert.That(Field("InstanceID").text, Is.EqualTo(record.ID));
        }

        [Test]
        public void Show_ExpandingANestedConditionGroup_DisplaysItsChildren()
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Single(row => row.name == "EventBlock-Any")
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ToggleNestedBlocks")
                .onClick.Invoke();

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventCard>().Select(card => card.name),
                Does.Contain("EventBlock-IsCaptured")
            );
        }

        [Test]
        public void Show_ExpandAllClicked_RevealsCollapsedDescendants()
        {
            OpenEvent();
            Click("CanvasCollapseAll");

            Click("CanvasExpandAll");

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventCard>().Select(card => card.name),
                Does.Contain("EventBlock-IsCaptured")
            );
        }

        [Test]
        public void Show_CollapseAllClicked_LeavesTopLevelAndUnconnectedCardsVisible()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            Click("CanvasExpandAll");

            Click("CanvasCollapseAll");

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventCard>().Select(card => card.name),
                Is.EquivalentTo(
                    new[]
                    {
                        "EventBlock-Activation",
                        "EventBlock-Conditionals",
                        "EventBlock-SendMessage",
                        "EventBlock-SetNodeState",
                        "EventBlock-SetDisplayStatus",
                        "EventBlock-RollOutcome",
                    }
                )
            );
        }

        [Test]
        public void Show_CollapseAllClicked_SelectsTheVisibleAncestorOfTheSelectedCard()
        {
            OpenEvent();
            Click("CanvasExpandAll");
            ClickBlock("IsCaptured");

            Click("CanvasCollapseAll");

            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("Conditionals").Node })
            );
        }

        [Test]
        public void Show_AddingTriggerInActivation_ListsItWithTheExistingTrigger()
        {
            OpenEvent();
            SelectActivation("Gameplay triggers");
            Choose("Gameplay triggers", "Add");
            Choose("Unit arrives");
            Click("EventInspectorBack");
            Choose("Gameplay triggers", "Add");
            Choose("Unit enters production");
            Click("EventInspectorBack");

            CollectionAssert.IsSubsetOf(
                new[] { "Unit arrives", "Unit enters production" },
                Editor.GetComponentsInChildren<SortableRowView>().Select(row => row.Title.text)
            );
        }

        [Test]
        public void Show_EditingScheduleInActivation_WritesTimingChange()
        {
            OpenEvent();
            ClickBlock("Activation");

            Field("MinimumTicks").onEndEdit.Invoke("123");
            SelectTab("Advanced");

            Assert.That(
                (string)
                    XElement
                        .Parse(XmlInput.text)
                        .Element("Schedule")
                        .Element("RandomDelay")
                        .Attribute("MinimumTicks"),
                Is.EqualTo("123")
            );
        }

        [Test]
        public void ApplyEvent_MissingScheduleTick_FocusesTheFieldAndKeepsTheDraft()
        {
            ContentPackEditorRecord record = OpenEvent();
            SelectActivation("At a specific tick");
            ClickBlock("SendMessage");
            EventSystem previous = EventSystem.current;
            var events = new GameObject("Event validation focus", typeof(EditModeEventSystem));
            try
            {
                EventSystem.current = events.GetComponent<EventSystem>();

                Click("ApplyXml");

                TMP_InputField tick = Field("Tick");
                Assert.That(
                    EventSystem.current.currentSelectedGameObject,
                    Is.SameAs(tick.gameObject)
                );
                Assert.That(
                    view.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                    Does.Contain("Enter a value for Tick under “At a specific tick”.")
                );
                Assert.That(
                    view.GetComponentsInChildren<Button>()
                        .Any(button => button.name == "OpenInvalidField"),
                    Is.False
                );
                Assert.That(
                    record.Catalog.Records.Single(item => item.ID == record.ID).Element,
                    Is.SameAs(record.Element)
                );

                tick.onEndEdit.Invoke("42");
                Assert.That(
                    view.GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text.StartsWith("Enter a value for Tick")),
                    Is.False
                );
                Click("ApplyXml");

                XElement accepted = record
                    .Catalog.Records.Single(item => item.ID == record.ID)
                    .Element;
                Assert.That(
                    (int?)accepted.Element("Schedule")?.Element("At")?.Attribute("Tick"),
                    Is.EqualTo(42)
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(events);
                if (previous != null && previous != EventSystem.current)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void ApplyEvent_MissingScheduleTickInAdvanced_FocusesTheSourcePosition()
        {
            OpenEvent();
            SelectActivation("At a specific tick");
            SelectTab("Advanced");
            string source = XmlInput.text;

            Click("ApplyXml");

            Assert.That(XmlInput.text, Is.EqualTo(source));
            Assert.That(source, Does.Contain("<At />"));
            Assert.That(
                XmlInput.stringPosition,
                Is.EqualTo(source.IndexOf("<At ", System.StringComparison.Ordinal) + 1)
            );
            Assert.That(Tab("Advanced").transform.Find("Selection").gameObject.activeSelf, Is.True);
        }

        [Test]
        public void ApplyEvent_FirstLineSchemaError_FocusesLineOne()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement source = XElement.Parse(XmlInput.text);
            source.SetAttributeValue("UnexpectedAttribute", "value");
            XmlInput.text = source.ToString();

            Click("ApplyXml");

            Assert.That(XmlInput.stringPosition, Is.InRange(1, XmlInput.text.IndexOf('\n') - 1));
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label =>
                        label.name == "Text" && label.transform.parent.name == "Notification"
                    )
                    .text,
                Does.StartWith("Line 1:")
            );
        }

        [Test]
        public void RevealValidationField_MalformedSource_FallsBackToXml()
        {
            OpenEvent();
            TMP_InputField source = view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "AdvancedXml");
            source.SetTextWithoutNotify("<GameEvent>");

            Assert.That(Editor.RevealValidationField(1, 2, "Edit this field."), Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DiscardEvent_AfterFailedApply_ClearsOnlyTheDraftError(bool replaceNotice)
        {
            OpenEvent();
            SelectActivation("At a specific tick");
            Click("ApplyXml");
            GameObject notice = view.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.text.StartsWith("Enter a value for Tick"))
                .transform.parent.gameObject;
            if (replaceNotice)
                view.RenderStatus("Project saved.", false);

            Click("DiscardXml");
            Assert.That(notice.activeSelf, Is.True);
            ClickConfirmation("Discard");

            Assert.That(view.GetComponentInChildren<ContentEditorXmlView>().HasDraft, Is.False);
            Assert.That(notice.activeSelf, Is.EqualTo(replaceNotice));
        }

        [Test]
        public void Show_RecurringActivationConfiguredForEach_WritesItsTargetAndAlias()
        {
            OpenEvent();
            SelectActivation("At a fixed interval");
            Field("Ticks").onEndEdit.Invoke("20");

            Choose("Run for each", "Add");
            Choose("Target selector", "Add");
            Choose("Select planets");
            Field("As").onEndEdit.Invoke("planet");
            SelectTab("Advanced");

            XElement scope = XElement.Parse(XmlInput.text).Element("ForEach");
            Assert.That(
                XNode.DeepEquals(
                    scope,
                    XElement.Parse("<ForEach As='planet'><From><SelectPlanets /></From></ForEach>")
                ),
                Is.True
            );
        }

        [Test]
        public void Show_SelectingAnotherBlock_KeepsThePaletteInPlace()
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "SearchPaletteBlocks")
                .text = "weighted";
            ContentEventPaletteButton item = Editor
                .GetComponentsInChildren<ContentEventPaletteButton>()
                .Single(button => button.name == "Palette-RollOutcome");

            ClickBlock("SendMessage");

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventPaletteButton>().Single(),
                Is.SameAs(item)
            );
        }

        [Test]
        public void Show_WorkspaceIsNarrow_OpensBlockDetailsAndReturnsToCanvas()
        {
            view.ZoomContent(0.75f);
            OpenEvent();
            ClickBlock("SendMessage");
            Assert.That(Field("Subject").gameObject.activeInHierarchy, Is.True);

            Click("EventInspectorBack");

            Assert.That(Editor.GetComponentInChildren<ContentEventCanvasViewport>(), Is.Not.Null);
        }

        [Test]
        public void Show_WorkspaceIsNarrow_OpensAndClosesThePalette()
        {
            view.ZoomContent(0.75f);
            OpenEvent();

            Click("EventPaletteToggle");
            Assert.That(PaletteItem("RollOutcome").isActiveAndEnabled, Is.True);
            Click("EventPaletteBack");

            Assert.That(Editor.GetComponentInChildren<ContentEventCanvasViewport>(), Is.Not.Null);
        }

        [Test]
        public void Show_MessageHasAnUnlistedSubjectId_DisplaysTheStoredIdInItsPicker()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("SendMessage")
                .Single()
                .SetAttributeValue("SubjectInstanceID", "CUSTOM_SUBJECT");
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("SendMessage");
            Choose("+ More options");

            TMP_Dropdown picker = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-SubjectInstanceID")
                .GetComponentInChildren<TMP_Dropdown>();
            Assert.That(picker.captionText.text, Is.EqualTo("CUSTOM_SUBJECT"));
        }

        [Test]
        public void Show_MessageExpanded_KeepsArtworkInTheMessageInspector()
        {
            OpenEvent();
            Click("CanvasExpandAll");
            ClickBlock("SendMessage");
            Choose("+ Background image");

            XElement message = Card("SendMessage").Node;
            Assert.That(
                Editor
                    .GetComponentsInChildren<Button>()
                    .Any(button => button.name == "PreviewAudio"),
                Is.False
            );
            Assert.That(
                Editor
                    .GetComponentsInChildren<ContentEventCard>()
                    .Select(card => card.Node)
                    .Intersect(message.Descendants()),
                Is.Empty
            );
            Assert.That(
                InspectorRows().Select(InspectorCaption),
                Does.Contain("- Background image")
            );
            Assert.That(
                Editor
                    .GetComponentsInChildren<TMP_Dropdown>()
                    .Any(dropdown => dropdown.name == "MessageSource-BackgroundImage"),
                Is.True
            );
        }

        [Test]
        public void Show_MessageFieldHelp_SitsBesideTheCaptionWhenResized()
        {
            OpenEvent();
            ClickBlock("SendMessage");
            var row = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(item => item.name == "EventField-Subject");
            var caption = row.transform.Find("Label").GetComponent<TMP_Text>();
            var marker = (RectTransform)row.GetComponentInChildren<HelpTooltipView>().transform;
            Canvas.ForceUpdateCanvases();
            foreach (int width in new[] { 220, 420 })
            {
                ((RectTransform)row.transform).SetSizeWithCurrentAnchors(
                    RectTransform.Axis.Horizontal,
                    width
                );
                caption.ForceMeshUpdate();
                Assert.That(
                    marker.anchoredPosition.x,
                    Is.EqualTo(
                            caption.textInfo.lineInfo[0].maxAdvance
                                - caption.rectTransform.rect.xMin
                                + 4
                        )
                        .Within(1)
                );
            }
        }

        [TestCase("BackgroundAudio", true)]
        [TestCase("OfficerVoice", false)]
        public void Show_MessageAudioPath_PreviewsTheCurrentClip(string setting, bool attribute)
        {
            OpenEvent();
            const string first = "Pack/Audio/first";
            const string second = "Pack/Audio/second";
            SetMessageDraft(message =>
            {
                message.Element(setting)?.Remove();
                message.Add(
                    new XElement(
                        setting,
                        attribute
                            ? (XObject)new XAttribute("Path", first)
                            : new XElement("Path", first)
                    )
                );
            });
            Choose("+ " + EventScriptNaming.Block(setting));
            var row = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(item => item.name == "EventField-Path");
            Button play = row.GetComponentsInChildren<Button>()
                .Single(button => button.name == "PreviewAudio");
            Canvas.ForceUpdateCanvases();
            TMP_Text playLabel = play.GetComponentInChildren<TMP_Text>();
            Assert.That(
                playLabel.rectTransform.rect.width,
                Is.GreaterThanOrEqualTo(playLabel.preferredWidth)
            );
            var requested = new System.Collections.Generic.List<string>();
            view.PreviewRequested += (kind, address, _) =>
            {
                Assert.AreEqual(ContentPackEditorMediaType.Audio, kind);
                requested.Add(address);
            };
            play.onClick.Invoke();
            var input = row.GetComponentInChildren<TMP_InputField>();
            input.text = "";
            Assert.IsFalse(play.interactable);
            input.text = second;
            input.onEndEdit.Invoke(second);
            Assert.IsTrue(play.interactable);
            play.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { first, second }, requested);
        }

        [Test]
        public void UndoText_RemovedMessageArtwork_RestoresTheImageInPlace()
        {
            OpenEvent();
            ClickBlock("SendMessage");
            XElement artwork = new(Card("SendMessage").Node.Element("BackgroundImage"));

            Choose("+ Background image");
            Choose("- Background image", "Add");
            Assert.That(Card("SendMessage").Node.Element("BackgroundImage"), Is.Null);

            Assert.That(view.UndoText(), Is.True);
            Assert.That(
                XNode.DeepEquals(artwork, Card("SendMessage").Node.Element("BackgroundImage")),
                Is.True
            );
        }

        [TestCase("BackgroundImage", "Use an image key", "Key", true)]
        [TestCase("BackgroundImage", "Use a binding", "Binding", false)]
        [TestCase("BackgroundAudio", "Use a binding", "Binding", true)]
        [TestCase("OfficerVoice", "Use the subject's voice preset", "Preset", true)]
        public void Show_ConfirmingAMediaSourceChange_ReplacesOnlyThatSource(
            string setting,
            string option,
            string source,
            bool useElement
        )
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message.Element(setting)?.Remove();
                message.Add(
                    new XElement(
                        setting,
                        useElement
                            ? new XElement("Path", "Pack/Tests/unavailable")
                            : new XAttribute("Path", "Pack/Tests/unavailable")
                    )
                );
            });
            XElement before = new(Card("SendMessage").Node);
            Choose("+ " + EventScriptNaming.Block(setting));

            SelectMessageSource(setting, option);
            ClickConfirmation("Replace");

            XElement current = Card("SendMessage").Node;
            XElement media = current.Element(setting);
            Assert.That(media.Attribute("Path"), Is.Null);
            Assert.That(media.Element("Path"), Is.Null);
            Assert.That(
                (string)media.Attribute(source) ?? (string)media.Element(source),
                Is.Not.Null
            );
            before.Element(setting).Remove();
            XElement otherSettings = new(current);
            otherSettings.Element(setting).Remove();
            Assert.That(XNode.DeepEquals(otherSettings, before), Is.True);
        }

        [Test]
        public void Show_CancelingAMediaSourceChange_KeepsTheActiveSource()
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message
                    .Element("BackgroundImage")
                    .ReplaceWith(new XElement("BackgroundImage", new XAttribute("Key", "report")));
            });
            Choose("+ Background image");

            SelectMessageSource("BackgroundImage", "Use an asset path");
            ClickConfirmation("Cancel");

            Assert.That(
                MessageSource("BackgroundImage").captionText.text,
                Is.EqualTo("Use an image key")
            );
            Assert.That(
                (string)Card("SendMessage").Node.Element("BackgroundImage").Attribute("Key"),
                Is.EqualTo("report")
            );
        }

        [Test]
        public void UndoText_MediaSourceChanged_RestoresTheLegacyElement()
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message
                    .Element("BackgroundImage")
                    .ReplaceWith(
                        new XElement(
                            "BackgroundImage",
                            new XElement("Path", "Pack/Tests/unavailable")
                        )
                    );
            });
            XElement before = new(Card("SendMessage").Node.Element("BackgroundImage"));
            Choose("+ Background image");
            SelectMessageSource("BackgroundImage", "Use an image key");
            ClickConfirmation("Replace");

            Assert.That(view.UndoText(), Is.True);

            Assert.That(
                XNode.DeepEquals(before, Card("SendMessage").Node.Element("BackgroundImage")),
                Is.True
            );
        }

        [Test]
        public void Show_ClearingAMediaSource_PromptsForAnotherSource()
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message
                    .Element("BackgroundImage")
                    .ReplaceWith(
                        new XElement(
                            "BackgroundImage",
                            new XElement("Path", "Pack/Tests/unavailable")
                        )
                    );
            });
            Choose("+ Background image");

            Field("Path").onEndEdit.Invoke(string.Empty);

            Assert.That(
                MessageSource("BackgroundImage").captionText.text,
                Is.EqualTo("Choose a source")
            );
        }

        [TestCase("BackgroundImage")]
        [TestCase("BackgroundAudio")]
        public void ApplyEvent_MediaSourceCleared_RejectsTheIncompleteSetting(string setting)
        {
            ContentPackEditorRecord record = OpenEvent();
            SetMessageDraft(message =>
            {
                message.Element(setting)?.Remove();
                message.Add(new XElement(setting, new XAttribute("Path", "Pack/Tests/asset")));
            });
            Choose("+ " + EventScriptNaming.Block(setting));
            Field("Path").onEndEdit.Invoke(string.Empty);

            Click("ApplyXml");

            Assert.That(
                view.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Has.Some.StartsWith(setting + " requires exactly one of")
            );
            Assert.That(
                record.Catalog.Records.Single(item => item.ID == record.ID).Element,
                Is.SameAs(record.Element)
            );
        }

        [Test]
        public void ApplyEvent_RecipientCleared_RejectsTheIncompleteMessage()
        {
            ContentPackEditorRecord record = OpenEvent();
            ClickBlock("SendMessage");
            Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-RecipientFactionInstanceID")
                .GetComponentInChildren<TMP_Dropdown>()
                .value = 0;

            Click("ApplyXml");

            Assert.That(
                view.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("SendMessage requires a recipient faction instance ID or binding.")
            );
            Assert.That(
                record.Catalog.Records.Single(item => item.ID == record.ID).Element,
                Is.SameAs(record.Element)
            );
        }

        [Test]
        public void ApplyEvent_OfficerVoiceWithBothSources_RejectsTheDraft()
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message.Element("OfficerVoice")?.Remove();
                message.Add(
                    new XElement(
                        "OfficerVoice",
                        new XAttribute("Path", "Pack/Tests/voice"),
                        new XAttribute("Preset", "Order")
                    )
                );
            });

            Click("ApplyXml");

            Assert.That(
                view.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("OfficerVoice requires exactly one of Path or Preset.")
            );
        }

        [Test]
        public void ApplyEvent_ConditionalParagraphAdded_PersistsItsTextAndCondition()
        {
            ContentPackEditorRecord record = OpenEvent();
            ClickBlock("SendMessage");
            Assert.That(
                HeadingHelp("Conditional text"),
                Does.Contain("Matching paragraphs appear in order")
            );
            Choose("Conditional text", "Add");
            Assert.That(HeadingHelp("Show when"), Does.StartWith("This paragraph always appears."));
            Field("Text").onEndEdit.Invoke("Send a second report when the officer is captured.");
            Choose("Show when", "Add");
            Choose("Is captured");
            Assert.That(
                HeadingHelp("Show when"),
                Does.Contain("all the conditions below are true")
            );
            TMP_Dropdown officer = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-OfficerInstanceID")
                .GetComponentInChildren<TMP_Dropdown>();
            officer.value = 1;
            Click("ApplyXml");

            XElement paragraph = record
                .Catalog.Records.Single(item => item.ID == record.ID)
                .Element.Descendants("SendMessage")
                .Single()
                .Element("BodySections")
                .Element("Section");
            Assert.That((string)paragraph.Element("Text"), Does.StartWith("Send a second report"));
            Assert.That(
                (string)
                    paragraph
                        .Element("Conditionals")
                        .Element("IsCaptured")
                        .Attribute("OfficerInstanceID"),
                Is.Not.Empty
            );
        }

        [Test]
        public void ApplyEvent_EditingADeeplyNestedParagraphCondition_PreservesItsGroups()
        {
            ContentPackEditorRecord record = OpenEvent();
            SetMessageDraft(message =>
            {
                message.SetElementValue("BodySections", string.Empty);
                message
                    .Element("BodySections")
                    .Add(
                        new XElement(
                            "Section",
                            new XElement("Text", "Nested report."),
                            new XElement(
                                "Conditionals",
                                new XElement(
                                    "All",
                                    new XElement(
                                        "Any",
                                        new XElement(
                                            "Not",
                                            new XElement(
                                                "TickCount",
                                                new XAttribute("Comparison", "GreaterThan"),
                                                new XAttribute("Ticks", "12")
                                            )
                                        )
                                    )
                                )
                            )
                        )
                    );
            });
            Choose("+ Paragraph 1");
            Choose("+ All of these conditions");
            Choose("+ Any of these conditions");
            Choose("+ None of these conditions");
            Choose("+ Tick count");
            Field("Ticks").onEndEdit.Invoke("375");

            Click("ApplyXml");

            XElement paragraph = record
                .Catalog.Records.Single(item => item.ID == record.ID)
                .Element.Descendants("Section")
                .Single();
            Assert.That(
                (string)
                    paragraph
                        .Element("Conditionals")
                        .Element("All")
                        .Element("Any")
                        .Element("Not")
                        .Element("TickCount")
                        .Attribute("Ticks"),
                Is.EqualTo("375")
            );
        }

        [Test]
        public void OnClick_CancelingRemovalOfAPopulatedParagraph_PreservesTheWholeParagraph()
        {
            OpenEvent();
            SetMessageParagraphs("A gated report.");
            Choose("+ Paragraph 1");
            Choose("Show when", "Add");
            Choose("Is captured");
            XElement before = new(Card("SendMessage").Node.Descendants("Section").Single());

            Choose("- Paragraph 1", "Add");
            ClickConfirmation("Cancel");

            Assert.That(
                XNode.DeepEquals(before, Card("SendMessage").Node.Descendants("Section").Single()),
                Is.True
            );
        }

        [Test]
        public void OnClick_RemovingTheLastParagraphCondition_ConfirmsBeforeMakingTextUnconditional()
        {
            OpenEvent();
            SetMessageParagraphs("A gated report.");
            Choose("+ Paragraph 1");
            Choose("Show when", "Add");
            Choose("Is captured");

            Choose("- Is captured", "Add");

            Assert.That(
                view.GetComponentInChildren<ActionDialogView>()
                    .GetComponentsInChildren<TMP_Text>()
                    .Select(label => label.text),
                Does.Contain("This paragraph will appear every time the message is sent.")
            );
            Assert.That(Card("SendMessage").Node.Descendants("IsCaptured"), Is.Not.Empty);
        }

        [Test]
        public void UndoText_LastParagraphConditionRemoved_RestoresTheGuard()
        {
            OpenEvent();
            SetMessageParagraphs("A gated report.");
            Choose("+ Paragraph 1");
            Choose("Show when", "Add");
            Choose("Is captured");
            XElement before = new(Card("SendMessage").Node.Descendants("Section").Single());

            Choose("- Is captured", "Add");
            ClickConfirmation("Remove condition");
            Assert.That(Card("SendMessage").Node.Descendants("Conditionals"), Is.Empty);

            Assert.That(view.UndoText(), Is.True);

            Assert.That(
                XNode.DeepEquals(before, Card("SendMessage").Node.Descendants("Section").Single()),
                Is.True
            );
        }

        [Test]
        public void Show_MessageWithKeyedBackgroundAndOverlay_UsesTheOverlayThumbnail()
        {
            OpenEvent();

            RawImage thumbnail = Card("SendMessage")
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "Artwork");
            Assert.That(thumbnail.texture, Is.Not.Null);
        }

        [Test]
        public void Show_MessageWithBoundRecipient_PresentsItsBindingAsTheRecipient()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("SendMessage")
                .Single()
                .SetAttributeValue("RecipientFactionBinding", "$recipient");
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("SendMessage");

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventFieldRow>().Select(row => row.name),
                Does.Contain("EventField-RecipientFactionBinding")
                    .And.Not.Contain("EventField-RecipientFactionInstanceID")
            );
        }

        [TestCase("Plan update")]
        [TestCase("")]
        public void Show_MessageWithBindingAndFixedRecipient_SummarizesTheBinding(string subject)
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message.SetElementValue("Subject", subject);
                message.SetAttributeValue("RecipientFactionBinding", "$recipient");
            });

            string summary = Card("SendMessage")
                .GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "Summary")
                .text;
            Assert.That(summary, Does.EndWith("$recipient").And.Not.Contain("Alliance"));
        }

        [Test]
        public void OnEndDrag_ParagraphDraggedPastAnExpandedParagraph_ReordersTheDraft()
        {
            OpenEvent();
            SetMessageParagraphs("First paragraph.", "Second paragraph.");
            SortableRowView[] initial = MessageParagraphRows();
            initial[0].onClick.Invoke();
            Canvas.ForceUpdateCanvases();
            SortableRowView[] rows = MessageParagraphRows();
            SortableRowView moved = rows[1];

            Vector2 target = RectCenter(rows[0].Grip.rectTransform);
            RectTransform list = (RectTransform)moved.transform.parent;
            Assert.That(
                RectTransformUtility.RectangleContainsScreenPoint(list, target),
                Is.True,
                $"List: {list.rect}, target: {target}"
            );
            RectTransform viewport = Editor
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(scroll => scroll.name == "BlockFields")
                .ScrollArea.ViewportRoot;
            Assert.That(
                RectTransformUtility.RectangleContainsScreenPoint(viewport, target),
                Is.True,
                $"Viewport: {viewport.rect}, target: {target}"
            );
            PointerEventData pointer = OnGrip(moved);
            moved.OnBeginDrag(pointer);
            Assert.That(moved.transform.parent, Is.Not.SameAs(list));
            pointer.position = target;
            moved.OnDrag(pointer);
            moved.OnEndDrag(pointer);

            Assert.That(
                Card("SendMessage")
                    .Node.Element("BodySections")
                    .Elements("Section")
                    .Select(section => (string)section.Element("Text")),
                Is.EqualTo(new[] { "Second paragraph.", "First paragraph." })
            );
        }

        [Test]
        public void Show_MessageAdvisorExpanded_ExposesTheAnimationFieldsInPlace()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("SendMessage")
                .Single()
                .SetElementValue("AdvisorNotification", string.Empty);
            xml.Descendants("AdvisorNotification")
                .Single()
                .Add(new XElement("Droid", new XAttribute("FrameCount", 4)));
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("SendMessage");

            Choose("+ Advisor notification");
            Choose("+ Droid");

            Assert.That(Field("FrameCount").text, Is.EqualTo("4"));
            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("SendMessage").Node })
            );
        }

        [Test]
        public void ApplyEvent_EditingMessageTitle_WritesTheSharedDraftToTheProject()
        {
            ContentPackEditorRecord original = OpenEvent();
            ClickBlock("SendMessage");
            Field("Subject").onEndEdit.Invoke("A new report");
            Click("ApplyXml");

            ContentPackEditorRecord accepted = original.Catalog.Records.Single(record =>
                record.ID == original.ID
            );
            Assert.That(
                (string)
                    accepted.Element.Element("Actions").Element("SendMessage").Element("Subject"),
                Is.EqualTo("A new report")
            );
        }

        [Test]
        public void Show_CanvasEditThenXmlView_DisplaysTheSameDraft()
        {
            OpenEvent();
            ClickBlock("SendMessage");
            Field("Body").onEndEdit.Invoke("First paragraph.\n\nSecond paragraph.");
            SelectTab("Advanced");

            Assert.That(
                (string)XElement.Parse(XmlInput.text).Descendants("Body").Single(),
                Is.EqualTo("First paragraph.\n\nSecond paragraph.")
            );
        }

        [Test]
        public void Show_XmlEditThenCanvasView_DisplaysTheEditedField()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("Subject").Single().Value = "Updated from XML";
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("SendMessage");

            Assert.That(Field("Subject").text, Is.EqualTo("Updated from XML"));
        }

        [Test]
        public void UndoText_TwoCanvasEdits_RevertsOnlyTheMostRecentEdit()
        {
            ContentPackEditorRecord record = OpenEvent();
            ClickBlock("SendMessage");
            Field("Subject").onEndEdit.Invoke("New title");
            Field("Body").onEndEdit.Invoke("New body");

            Assert.That(view.UndoText(), Is.True);
            Assert.That(Field("Subject").text, Is.EqualTo("New title"));
            Assert.That(
                Field("Body").text,
                Is.EqualTo((string)record.Element.Descendants("Body").Single())
            );
        }

        [Test]
        public void Show_ActionPalette_ListsActionsUnderAlphabeticalTopics()
        {
            OpenEvent();
            var palette = Editor
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(scroll => scroll.name == "PaletteBlocks");
            var headings = palette.GetComponentsInChildren<ContentEventEditorRow>();
            Assert.That(
                headings.Select(InspectorCaption),
                Is.EqualTo(
                    new[]
                    {
                        "Event logic",
                        "Factions",
                        "Officers",
                        "Planets",
                        "Presentation",
                        "The Force",
                        "Units",
                    }
                )
            );
            foreach (
                var (block, topic) in new[]
                {
                    ("CreateOffMapLocation", "Planets"),
                    ("TriggerDuel", "Officers"),
                }
            )
            {
                int index = PaletteItem(block).transform.GetSiblingIndex();
                var heading = headings.Last(row => row.transform.GetSiblingIndex() < index);
                Assert.That(InspectorCaption(heading), Is.EqualTo(topic), block);
            }
        }

        [TestCase("Ownership", "ChangeOwner")]
        [TestCase("Intelligence", "RevealToFaction")]
        [TestCase("Video", "PlayVideo")]
        public void Show_SearchingActions_FindsActionsForThatSubject(string category, string action)
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "SearchPaletteBlocks")
                .text = category;

            Assert.That(
                Editor
                    .GetComponentsInChildren<ContentEventPaletteButton>()
                    .Select(item => item.name),
                Is.EquivalentTo(new[] { "Palette-" + action })
            );
        }

        [Test]
        public void Show_PaletteSearch_AddsTheChosenActionToTheCanvas()
        {
            OpenEvent();
            Editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "SearchPaletteBlocks")
                .text = "weighted";
            Editor
                .GetComponentsInChildren<ContentEventPaletteButton>()
                .Single(item => item.name == "Palette-RollOutcome")
                .GetComponent<Button>()
                .onClick.Invoke();

            Assert.That(
                Editor.GetComponentsInChildren<ContentEventCard>().Select(card => card.name),
                Does.Contain("EventBlock-RollOutcome")
            );
        }

        [Test]
        public void Show_ElseSlotSelected_AddsTheBlockToTheFalseBranch()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Actions")
                .Add(new XElement("If", new XElement("Conditionals"), new XElement("Actions")));
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("If");
            Choose("Else · If false", "Add");
            var search = Editor
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "SearchInspectorChoices");
            search.text = "presentation";
            Assert.That(
                InspectorRows().Select(InspectorCaption),
                Is.EqualTo(
                    new[]
                    {
                        "Clear display status",
                        "Play video",
                        "Send a message",
                        "Set display name",
                        "Set display status",
                    }
                )
            );
            search.text = string.Empty;
            Choose("Set node state");

            SelectTab("Advanced");
            Assert.That(
                XElement
                    .Parse(XmlInput.text)
                    .Descendants("If")
                    .Single()
                    .Element("Else")
                    ?.Element("SetNodeState"),
                Is.Not.Null
            );
        }

        [Test]
        public void Show_TriggerBinding_ListsArgumentsAllowedByItsSchemaAndResult()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Schedule")
                .ReplaceWith(
                    XElement.Parse(
                        "<Triggers><UnitArrived><Bindings><Bind As='destination' Argument='Destination'/></Bindings></UnitArrived></Triggers>"
                    )
                );
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("Activation");
            Choose("Unit arrives");
            Choose("Capture result argument");

            TMP_Dropdown argument = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-Argument")
                .GetComponentInChildren<TMP_Dropdown>();
            Assert.That(
                argument.options.Skip(1).Select(option => option.text.Split('·')[0].Trim()),
                Is.EquivalentTo(
                    new[] { "Unit", "Destination", "Off map destination", "Movement group ID" }
                )
            );
        }

        [Test]
        public void OnDrag_CardDragged_ChangesItsCanvasPosition()
        {
            OpenEvent();
            (Vector2 before, Vector2 after) = DragCard("SendMessage");

            Assert.That(after, Is.Not.EqualTo(before));
        }

        [Test]
        public void OnDrag_ActivationCardDragged_ChangesItsCanvasPosition()
        {
            OpenEvent();
            (Vector2 before, Vector2 after) = DragCard("Activation");

            Assert.That(after, Is.Not.EqualTo(before));
        }

        [TestCase("SendMessage", "Any")]
        [TestCase("SendMessage", "Activation")]
        [TestCase("Activation", "SendMessage")]
        public void OnDrag_SelectedCardDragged_MovesTheOtherSelectedCardByTheSameAmount(
            string dragged,
            string peer
        )
        {
            OpenEvent();
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .SetSelection(Card(dragged).Node, Card(peer).Node);
            Vector2 peerBefore = ((RectTransform)Card(peer).transform).anchoredPosition;

            (Vector2 before, Vector2 after) = DragCard(dragged);

            Vector2 peerAfter = ((RectTransform)Card(peer).transform).anchoredPosition;
            Assert.That(
                Vector2.Distance(peerAfter, peerBefore + (after - before)),
                Is.LessThan(0.001f)
            );
        }

        [TestCase("Any")]
        [TestCase("Activation")]
        public void Show_ReopeningAnEventAfterAGroupDrag_RestoresTheGroupPositions(string peer)
        {
            ContentPackEditorRecord record = OpenEvent();
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .SetSelection(Card("SendMessage").Node, Card(peer).Node);
            DragCard("SendMessage");
            Vector2 message = ((RectTransform)Card("SendMessage").transform).anchoredPosition;
            Vector2 peerPosition = ((RectTransform)Card(peer).transform).anchoredPosition;

            ReopenEvent(record);

            Assert.That(
                new[]
                {
                    ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                    ((RectTransform)Card(peer).transform).anchoredPosition,
                },
                Is.EqualTo(new[] { message, peerPosition })
            );
        }

        [Test]
        public void OnEndDrag_ConditionDraggedFromItsInspectorRow_ReordersTheDraft()
        {
            SortableRowView[] rows = OpenConditionGroup();
            SortableRowView moved = rows.Last();
            PointerEventData pointer = OnGrip(moved);

            moved.OnBeginDrag(pointer);
            pointer.position = RectCenter(rows[0].Rect) + Vector2.up * 4f;
            moved.OnDrag(pointer);
            moved.OnEndDrag(pointer);
            SelectTab("Advanced");

            XElement group = XElement.Parse(XmlInput.text).Descendants("Any").First();
            Assert.That(
                group.Elements().Select(element => element.Name.LocalName),
                Is.EqualTo(new[] { "IsOnMission", "IsCaptured", "IsKilled", "IsInTransit" })
            );
        }

        [Test]
        public void OnEndDrag_ConditionDroppedOnItsSlotHeading_LeavesTheDraftOrderInPlace()
        {
            SortableRowView moved = OpenConditionGroup().Last();
            ContentEventEditorRow heading = InspectorRows()
                .Single(row => InspectorCaption(row) == "Conditions");
            PointerEventData pointer = OnGrip(moved);

            moved.OnBeginDrag(pointer);
            pointer.position = RectCenter((RectTransform)heading.transform);
            moved.OnDrag(pointer);
            moved.OnEndDrag(pointer);
            SelectTab("Advanced");

            XElement group = XElement.Parse(XmlInput.text).Descendants("Any").First();
            Assert.That(group.Elements().First().Name.LocalName, Is.EqualTo("IsCaptured"));
        }

        [TestCase("SetNodeState")]
        [TestCase("IsKilled")]
        public void Show_ChildBlockInspected_LeavesSiblingOrderInTheParent(string child)
        {
            OpenEvent();
            Click("CanvasExpandAll");
            ClickBlock(child);

            Assert.That(Editor.GetComponentsInChildren<SortableRowView>(), Is.Empty);
        }

        [Test]
        public void Show_EventDetailsInspected_DisplaysTheTopLevelActionOrder()
        {
            OpenEvent();

            Assert.That(
                Editor.GetComponentsInChildren<SortableRowView>().Select(row => row.ItemID),
                Is.EqualTo(new[] { "SendMessage", "SetNodeState", "SetDisplayStatus" })
            );
        }

        [Test]
        public void OnClick_AddConditionCommand_OpensConditionChoices()
        {
            OpenConditionGroup();
            Button add = InspectorRows()
                .Single(row => InspectorCaption(row) == "Conditions")
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == "Add condition"
                );

            add.onClick.Invoke();

            Assert.That(
                Editor
                    .GetComponentsInChildren<TMP_Text>()
                    .Single(text => text.name == "InspectorTitle")
                    .text,
                Is.EqualTo("Add condition")
            );
        }

        [Test]
        public void OnClick_ConditionRowClicked_InspectsTheCondition()
        {
            SortableRowView row = OpenConditionGroup().Single(item => item.ItemID == "IsKilled");

            row.onClick.Invoke();

            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("IsKilled").Node })
            );
        }

        [Test]
        public void OnClick_BackFromConditionRow_ReturnsToItsGroup()
        {
            SortableRowView row = OpenConditionGroup().Single(item => item.ItemID == "IsKilled");
            row.onClick.Invoke();

            Click("EventInspectorBack");

            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("Any").Node })
            );
        }

        [Test]
        public void Show_ChildInspectorCommands_PlacesBackOppositeRemove()
        {
            SortableRowView row = OpenConditionGroup().Single(item => item.ItemID == "IsKilled");
            row.onClick.Invoke();
            Button[] buttons = Editor.GetComponentsInChildren<Button>();

            var back = (RectTransform)
                buttons.Single(button => button.name == "EventInspectorBack").transform;
            var remove = (RectTransform)
                buttons.Single(button => button.name == "RemoveEventBlock").transform;

            Assert.That(
                new[] { back.anchorMin, remove.anchorMin },
                Is.EqualTo(new[] { Vector2.up, Vector2.one })
            );
            Assert.That(back.anchoredPosition.y, Is.EqualTo(remove.anchoredPosition.y));
        }

        [Test]
        public void OnClick_BackFromTwoNestedRows_RetracesTheOpenedGroups()
        {
            OpenEvent();
            ClickBlock("Not");
            Choose("Any of these conditions");
            Editor
                .GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "IsKilled")
                .onClick.Invoke();

            Click("EventInspectorBack");
            Click("EventInspectorBack");

            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("Not").Node })
            );
        }

        [Test]
        public void OnClick_BackFromTopLevelAction_ReturnsToEventDetails()
        {
            ContentPackEditorRecord record = OpenEvent();
            Editor
                .GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "SetNodeState")
                .onClick.Invoke();

            Click("EventInspectorBack");

            Assert.That(Field("InstanceID").text, Is.EqualTo(record.ID));
        }

        [Test]
        public void OnClick_BackFromScrolledConditionList_RestoresTheListPosition()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement source = XElement.Parse(XmlInput.text);
            XElement conditions = source.Descendants("Any").First();
            XElement condition = conditions.Element("IsCaptured");
            conditions.AddFirst(Enumerable.Range(0, 25).Select(_ => new XElement(condition)));
            XmlInput.text = source.ToString();
            SelectTab("General");
            ClickBlock("Any");
            Canvas.ForceUpdateCanvases();
            ScrollAreaView scroll = Editor
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(layout => layout.name == "BlockFields")
                .ScrollArea;
            scroll.VerticalNormalizedPosition = 0.1f;
            Editor
                .GetComponentsInChildren<SortableRowView>()
                .Single(row => row.ItemID == "IsOnMission")
                .onClick.Invoke();

            Click("EventInspectorBack");

            Assert.That(scroll.VerticalNormalizedPosition, Is.EqualTo(0.1f).Within(0.001f));
        }

        [Test]
        public void OnPointerEnter_HoveringAnInlineCondition_HighlightsTheMatchingCanvasCard()
        {
            SortableRowView[] rows = OpenConditionGroup(expandCanvas: true);
            SortableRowView hovered = rows.Single(row => row.ItemID == "IsKilled");
            Outline other = Card("IsCaptured").GetComponent<Outline>();
            Color otherBorder = other.effectColor;

            hovered.OnPointerEnter(new PointerEventData(EventSystem.current));

            Color highlight = view.GetComponent<ContentEditorAppearance>()
                .ColorFor(ContentEditorColorRole.Text);
            Assert.That(
                new[] { Card("IsKilled").GetComponent<Outline>().effectColor, other.effectColor },
                Is.EqualTo(new[] { highlight, otherBorder })
            );
        }

        [Test]
        public void OnPointerExit_LeavingAnInlineCondition_RestoresTheCardSelectionOutline()
        {
            SortableRowView row = OpenConditionGroup(expandCanvas: true)
                .Single(item => item.ItemID == "IsKilled");
            ContentEventCard card = Card("IsKilled");
            Editor.GetComponentInChildren<ContentEventCanvasView>().SetSelection(card.Node);
            Outline outline = card.GetComponent<Outline>();
            Color selected = outline.effectColor;
            PointerEventData pointer = new(EventSystem.current);
            row.OnPointerEnter(pointer);

            row.OnPointerExit(pointer);

            Assert.That(outline.effectColor, Is.EqualTo(selected));
        }

        [Test]
        public void Show_ReopeningAnArrangedEvent_RestoresTheMovedCardPosition()
        {
            ContentPackEditorRecord record = OpenEvent();
            (_, Vector2 moved) = DragCard("SendMessage");

            ReopenEvent(record);

            Assert.That(
                ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                Is.EqualTo(moved)
            );
        }

        [Test]
        public void Arrange_ConnectedCardsMoved_RestoresFlowPositionsAfterReopening()
        {
            ContentPackEditorRecord record = OpenEvent();
            (Vector2 message, _) = DragCard("SendMessage");
            (Vector2 condition, _) = DragCard("Any");

            Click("CanvasArrange");
            ReopenEvent(record);

            Assert.That(
                new[]
                {
                    ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                    ((RectTransform)Card("Any").transform).anchoredPosition,
                },
                Is.EqualTo(new[] { message, condition })
            );
        }

        [Test]
        public void Arrange_UnconnectedCardsDroppedAtTheSamePoint_StacksThemBesideTheFlow()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            DropBlock("SetEventVariable");

            Click("CanvasArrange");

            var activation = (RectTransform)Card("Activation").transform;
            var first = (RectTransform)Card("RollOutcome").transform;
            var second = (RectTransform)Card("SetEventVariable").transform;
            Assert.That(
                first.anchoredPosition.x + first.rect.width,
                Is.LessThan(activation.anchoredPosition.x)
            );
            Assert.That(second.anchoredPosition.x, Is.EqualTo(first.anchoredPosition.x));
            Assert.That(
                second.anchoredPosition.y,
                Is.LessThan(first.anchoredPosition.y - first.rect.height)
            );
        }

        [Test]
        public void Arrange_EventHasAnUnconnectedCard_PreservesDraftXml()
        {
            OpenEvent();
            SelectTab("Advanced");
            string original = XmlInput.text;
            SelectTab("General");
            DropBlock("RollOutcome");

            Click("CanvasArrange");
            SelectTab("Advanced");

            Assert.That(XmlInput.text, Is.EqualTo(original));
        }

        [TestCase(KeyCode.Delete)]
        [TestCase(KeyCode.Backspace)]
        public void HandleKeyboardShortcut_DeletingOneCard_LeavesItsNeighborsInOrder(KeyCode key)
        {
            OpenEvent();
            ClickBlock("SetNodeState");

            Assert.That(PressDelete(key), Is.True);
            Assert.That(PressDelete(key), Is.False);
            SelectTab("Advanced");

            Assert.That(
                XElement
                    .Parse(XmlInput.text)
                    .Element("Actions")
                    .Elements()
                    .Select(node => node.Name.LocalName),
                Is.EqualTo(new[] { "SendMessage", "SetDisplayStatus" })
            );
        }

        [TestCase(KeyCode.Delete, false)]
        [TestCase(KeyCode.Delete, true)]
        [TestCase(KeyCode.Backspace, false)]
        [TestCase(KeyCode.Backspace, true)]
        public void HandleKeyboardShortcut_DeletingConnectedAndUnconnectedCards_RequiresConfirmation(
            KeyCode key,
            bool accept
        )
        {
            OpenEvent();
            DropBlock("RollOutcome");
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .SetSelection(Card("SetNodeState").Node, Card("RollOutcome").Node);

            Assert.That(PressDelete(key), Is.True);
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>();
            Assert.That(
                dialog.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Contain("Delete 2 blocks?")
            );
            Assert.That(Card("SetNodeState").Node.Parent, Is.Not.Null);
            Assert.That(Card("RollOutcome").Node.Parent, Is.Null);
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button =>
                    button.GetComponentInChildren<TMP_Text>().text == (accept ? "Delete" : "Cancel")
                )
                .onClick.Invoke();

            string[] remaining = Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Select(card => card.name)
                .ToArray();
            Assert.That(
                remaining.Count(name =>
                    name is "EventBlock-SetNodeState" or "EventBlock-RollOutcome"
                ),
                Is.EqualTo(accept ? 0 : 2)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleKeyboardShortcut_DeletingAGroup_CountsEachNestedBlockOnce(
            bool selectChild
        )
        {
            OpenEvent();
            ClickBlock("Any");
            if (selectChild)
            {
                Card("Any")
                    .GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ToggleNestedBlocks")
                    .onClick.Invoke();
                Editor
                    .GetComponentInChildren<ContentEventCanvasView>()
                    .SetSelection(Card("Any").Node, Card("IsCaptured").Node);
            }

            Assert.That(PressDelete(), Is.True);

            Assert.That(
                view.GetComponentInChildren<ActionDialogView>()
                    .GetComponentsInChildren<TMP_Text>()
                    .Select(label => label.text),
                Does.Contain("Delete 5 blocks?")
            );
        }

        [Test]
        public void HandleKeyboardShortcut_DeletingTheLastCondition_ConfirmsRemovalOfTheGate()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("Not").Remove();
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("IsActive");

            Assert.That(PressDelete(), Is.True);

            Assert.That(
                view.GetComponentInChildren<ActionDialogView>()
                    .GetComponentsInChildren<TMP_Text>()
                    .Select(label => label.text),
                Does.Contain("Delete 2 blocks?")
            );
        }

        [Test]
        public void HandleKeyboardShortcut_DeletingMessageWithArtwork_ConfirmsTheRemoval()
        {
            OpenEvent();
            ClickBlock("SendMessage");
            Assert.That(PressDelete(), Is.True);

            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Not.Null);
            Assert.That(Card("SendMessage").Node.Parent, Is.Not.Null);
        }

        [Test]
        public void HandleKeyboardShortcut_DeleteOnActivation_IgnoresTheShortcut()
        {
            OpenEvent();
            ClickBlock("Activation");

            Assert.That(PressDelete(), Is.False);
        }

        [Test]
        public void OnEndDrag_PaletteBlockDropped_LeavesTheEventDraftUnchanged()
        {
            OpenEvent();
            SelectTab("Advanced");
            string original = XmlInput.text;
            SelectTab("General");

            DropBlock("RollOutcome");
            SelectTab("Advanced");

            Assert.That(XmlInput.text, Is.EqualTo(original));
        }

        [Test]
        public void OnEndDrag_PaletteBlockPlaced_MatchesThePreviewBounds()
        {
            OpenEvent();
            ContentEventPaletteButton item = PaletteItem("RollOutcome");
            PointerEventData pointer = PalettePointer();
            item.OnBeginDrag(pointer);
            pointer.position += new Vector2(20, 25);
            item.OnDrag(pointer);
            RectTransform preview = (RectTransform)
                view.GetComponentsInChildren<ContentEventCard>()
                    .Single(card => card.name == "PaletteCardPreview")
                    .transform;
            Vector3[] previewCorners = new Vector3[4];
            preview.GetWorldCorners(previewCorners);

            item.OnEndDrag(pointer);

            Vector3[] cardCorners = new Vector3[4];
            ((RectTransform)Card("RollOutcome").transform).GetWorldCorners(cardCorners);
            Assert.That(cardCorners.Zip(previewCorners, Vector3.Distance), Is.All.LessThan(0.01f));
        }

        [Test]
        public void Show_ReopeningAnEventWithAnUnconnectedBlock_RestoresItsPlacement()
        {
            ContentPackEditorRecord record = OpenEvent();
            DropBlock("RollOutcome");
            Vector2 position = ((RectTransform)Card("RollOutcome").transform).anchoredPosition;

            ReopenEvent(record);

            ContentEventCard restored = Card("RollOutcome");
            Assert.That(
                restored
                    .GetComponentsInChildren<Button>()
                    .Any(button => button.name == "ConnectionSocket"),
                Is.True
            );
            Assert.That(((RectTransform)restored.transform).anchoredPosition, Is.EqualTo(position));
        }

        [Test]
        public void OnPointerClick_AttachedWireDroppedOnEmptyCanvas_DisconnectsTheCardInPlace()
        {
            OpenEvent();
            var canvas = Editor.GetComponentInChildren<ContentEventCanvasView>();
            XElement message = Card("SendMessage").Node;
            XElement state = Card("SetNodeState").Node;
            Vector2 messagePosition = canvas.PositionOf(message);
            Vector2 statePosition = canvas.PositionOf(state);

            StartWire("SendMessage");
            ClickWireBackground();

            XElement parkedMessage = Card("SendMessage").Node;
            Assert.That(parkedMessage.Parent, Is.Null);
            Assert.That(canvas.PositionOf(parkedMessage), Is.EqualTo(messagePosition));
            Assert.That(canvas.PositionOf(state), Is.EqualTo(statePosition));
        }

        [Test]
        public void OnPointerClick_AttachedActionRewired_MovesItsOriginalXml()
        {
            OpenEvent();
            string message = Card("SendMessage").Node.ToString(SaveOptions.DisableFormatting);

            StartWire("SendMessage");
            ClickWireTarget("SetNodeState");
            SelectTab("Advanced");

            XElement[] actions = XElement
                .Parse(XmlInput.text)
                .Element("Actions")
                .Elements()
                .ToArray();
            Assert.That(
                actions.Select(node => node.Name.LocalName),
                Is.EqualTo(new[] { "SetNodeState", "SendMessage", "SetDisplayStatus" })
            );
            Assert.That(actions[1].ToString(SaveOptions.DisableFormatting), Is.EqualTo(message));
        }

        [Test]
        public void OnPointerClick_ParkedArtworkFromAnEarlierLayout_ReconnectsAsAMessageSetting()
        {
            ContentPackEditorRecord record = FirstEvent();
            XElement image = new(record.Element.Descendants("BackgroundImage").Single());
            SaveParkedMessageSetting(record, "Actions/SendMessage", image);
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("BackgroundImage").Single().Remove();
            XmlInput.text = xml.ToString();
            SelectTab("General");

            StartWire("BackgroundImage");
            ClickWireTarget("SendMessage");

            Assert.That(
                XNode.DeepEquals(image, Card("SendMessage").Node.Element("BackgroundImage")),
                Is.True
            );
            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("SendMessage").Node })
            );
        }

        [Test]
        public void OnPointerClick_ParkedParagraphCondition_ReconnectsToItsInlineSlot()
        {
            ContentPackEditorRecord record = FirstEvent();
            XElement condition = new(record.Element.Descendants("IsCaptured").First());
            SaveParkedMessageSetting(
                record,
                "Actions/SendMessage/BodySections/Section/Conditionals",
                condition
            );
            OpenEvent();
            SetMessageParagraphs("A conditional report.");
            Click("CanvasCollapseAll");

            StartWire("IsCaptured");
            ClickWireTarget("SendMessage");

            Assert.That(
                XNode.DeepEquals(
                    condition,
                    Card("SendMessage")
                        .Node.Descendants("Section")
                        .Single()
                        .Element("Conditionals")
                        .Element("IsCaptured")
                ),
                Is.True
            );
        }

        [TestCase(1)]
        [TestCase(2)]
        public void OnPointerClick_ParkedConditionHasSeveralTargets_ConnectsToTheChosenParagraph(
            int paragraph
        )
        {
            ContentPackEditorRecord record = FirstEvent();
            XElement condition = new(record.Element.Descendants("IsCaptured").First());
            SaveParkedMessageSetting(
                record,
                "Actions/SendMessage/BodySections/Section/Conditionals",
                condition
            );
            OpenEvent();
            SetMessageParagraphs("First report.", "Second report.");
            Click("CanvasCollapseAll");
            StartWire("IsCaptured");
            ClickWireTarget("SendMessage");

            Choose($"Paragraph {paragraph} · Show when");

            XElement[] sections = Card("SendMessage").Node.Descendants("Section").ToArray();
            Assert.That(
                XNode.DeepEquals(
                    condition,
                    sections[paragraph - 1].Element("Conditionals").Element("IsCaptured")
                ),
                Is.True
            );
            Assert.That(sections[2 - paragraph].Element("Conditionals"), Is.Null);
        }

        [Test]
        public void OnPointerClick_ParkedConditionHasMatchingGroups_ConnectsToTheChosenGroup()
        {
            ContentPackEditorRecord record = FirstEvent();
            XElement condition = new(record.Element.Descendants("IsCaptured").First());
            SaveParkedMessageSetting(
                record,
                "Actions/SendMessage/BodySections/Section/Conditionals/All",
                condition
            );
            OpenEvent();
            SetMessageDraft(message =>
            {
                message.Element("BodySections")?.Remove();
                message.Add(
                    new XElement(
                        "BodySections",
                        new XElement(
                            "Section",
                            new XElement("Text", "A report with two groups."),
                            new XElement("Conditionals", new XElement("All"), new XElement("All"))
                        )
                    )
                );
            });
            Click("CanvasCollapseAll");
            StartWire("IsCaptured");
            ClickWireTarget("SendMessage");

            Choose("Paragraph 1 · All of these conditions 2");

            XElement[] groups = Card("SendMessage").Node.Descendants("All").ToArray();
            Assert.That(XNode.DeepEquals(condition, groups[1].Element("IsCaptured")), Is.True);
            Assert.That(groups[0].Element("IsCaptured"), Is.Null);
        }

        [Test]
        public void TryCancel_AttachedWireHeld_RestoresTheOriginalConnection()
        {
            OpenEvent();
            XElement action = Card("SetNodeState").Node;
            XElement parent = action.Parent;
            StartWire("SetNodeState");

            Assert.That(PressDelete(KeyCode.Backspace), Is.False);
            Assert.That(view.TryCancel(), Is.True);

            Assert.That(WireSurface().activeSelf, Is.False);
            Assert.That(action.Parent, Is.SameAs(parent));
            Assert.That(view.CanUndoText, Is.False);
        }

        [Test]
        public void UndoText_DisconnectedAction_RestoresOnlyTheAttachedCard()
        {
            OpenEvent();
            StartWire("SetNodeState");
            ClickWireBackground();

            Assert.That(view.UndoText(), Is.True);

            Assert.That(Card("SetNodeState").Node.Parent?.Name.LocalName, Is.EqualTo("Actions"));
            Assert.That(view.FindUnconnectedEvent(), Is.Null);
        }

        [Test]
        public void DiscardEvent_DisconnectedAction_RestoresOnlyTheAttachedCard()
        {
            OpenEvent();
            StartWire("SetNodeState");
            ClickWireBackground();
            Click("ApplyXml");
            Button errorLink = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField");
            Click("DiscardXml");
            ClickConfirmation("Discard");

            Assert.That(Card("SetNodeState").Node.Parent?.Name.LocalName, Is.EqualTo("Actions"));
            Assert.That(view.FindUnconnectedEvent(), Is.Null);
            Assert.That(errorLink.transform.parent.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void ApplyEvent_UnconnectedCard_LinksToTheCardAndRejectsTheDraft()
        {
            ContentPackEditorRecord record = OpenEvent();
            StartWire("SetNodeState");
            ClickWireBackground();
            SelectTab("Advanced");

            Click("ApplyXml");
            OpenConnectionErrorLink();

            Assert.That(Tab("General").transform.Find("Selection").gameObject.activeSelf, Is.True);
            Assert.That(
                record
                    .Catalog.Records.Single(item => item.Key == record.Key)
                    .Element.Descendants("SetNodeState"),
                Is.Not.Empty
            );
            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("SetNodeState").Node })
            );
        }

        [Test]
        public void FindUnconnectedEvent_CardInAnotherEvent_LinksToItsCanvas()
        {
            ContentPackEditorRecord record = OpenEvent();
            DropBlock("RollOutcome");
            SelectRecord(record.Catalog.Records.First(other => other.Key != record.Key));

            ContentEditorValidationIssue issue = view.FindUnconnectedEvent();
            Assert.That(issue.BlocksSave, Is.True);
            Assert.That(view.CheckEventConnections(), Is.False);
            OpenConnectionErrorLink();

            Assert.That(
                Editor.GetComponentInChildren<ContentEventCanvasView>().SelectedNodes,
                Is.EqualTo(new[] { Card("RollOutcome").Node })
            );
        }

        [Test]
        public void OnPointerClick_WireConnectedToAnAction_InsertsAfterThatAction()
        {
            OpenEvent();
            DropBlock("RollOutcome");

            StartWire("RollOutcome");
            ClickWireTarget("SendMessage");
            SelectTab("Advanced");

            XElement actions = XElement.Parse(XmlInput.text).Element("Actions");
            Assert.That(
                actions.Element("SendMessage").ElementsAfterSelf().First().Name.LocalName,
                Is.EqualTo("RollOutcome")
            );
        }

        [Test]
        public void OnPointerClick_WireConnectedToIf_AttachesToTheChosenBranch()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Actions")
                .Add(new XElement("If", new XElement("Conditionals"), new XElement("Actions")));
            XmlInput.text = xml.ToString();
            SelectTab("General");
            DropBlock("RollOutcome");

            StartWire("RollOutcome");
            ClickWireTarget("If");
            Choose("Else · If false");
            SelectTab("Advanced");

            Assert.That(
                XElement
                    .Parse(XmlInput.text)
                    .Descendants("If")
                    .Single()
                    .Element("Else")
                    ?.Element("RollOutcome"),
                Is.Not.Null
            );
        }

        [TestCase("SendMessage", ContentEditorColorRole.Success)]
        [TestCase("Any", ContentEditorColorRole.Error)]
        public void OnPointerMove_WireOverACard_HighlightsItsCompatibility(
            string target,
            ContentEditorColorRole expectedRole
        )
        {
            OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");
            ContentEditorColorMode mode =
                Editor.GetComponentInParent<ContentEditorAppearance>()?.Mode
                ?? ContentEditorColorMode.Dark;

            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .OnPointerMove(WirePointer(target));

            Assert.That(
                (Color32)Card(target).GetComponent<Outline>().effectColor,
                Is.EqualTo((Color32)ContentEditorAppearance.ColorFor(mode, expectedRole))
            );
        }

        [Test]
        public void Show_UnconnectedSocket_DisplaysAnOpenCenter()
        {
            OpenEvent();
            DropBlock("RollOutcome");

            Assert.That(
                ConnectionSocket("RollOutcome")
                    .GetComponentsInChildren<Image>()
                    .Any(image => image.name == "OpenSocketCenter"),
                Is.True
            );
            Assert.That(
                ConnectionSocket("SendMessage")
                    .GetComponentsInChildren<Image>()
                    .Any(image => image.name == "OpenSocketCenter"),
                Is.False
            );
        }

        [TestCase("Activation", "Conditionals")]
        [TestCase("SendMessage", "SetNodeState")]
        public void Show_SequenceWire_ShowsSocketsAtBothCardEdges(string from, string to)
        {
            OpenEvent();
            var source = (RectTransform)Card(from).transform;
            var destination = (RectTransform)Card(to).transform;
            Image output = source
                .GetComponentsInChildren<Image>()
                .Single(image => image.name == "BottomOutputSocket");
            Button input = ConnectionSocket(to);
            Vector2 sourcePoint = source.InverseTransformPoint(output.transform.position);
            Vector2 destinationPoint = destination.InverseTransformPoint(input.transform.position);

            Assert.That(
                Vector2.Distance(sourcePoint, new Vector2(source.rect.center.x, source.rect.yMin)),
                Is.LessThan(0.01f)
            );
            Assert.That(
                Vector2.Distance(
                    destinationPoint,
                    new Vector2(destination.rect.center.x, destination.rect.yMax)
                ),
                Is.LessThan(0.01f)
            );
        }

        [Test]
        public void TryCancel_PickedUpWire_RestoresItsOutputSocket()
        {
            OpenEvent();
            Image output = Card("SendMessage")
                .GetComponentsInChildren<Image>()
                .Single(image => image.name == "BottomOutputSocket");

            StartWire("SetNodeState");
            Assert.That(output.gameObject.activeSelf, Is.False);
            view.TryCancel();

            Assert.That(output.gameObject.activeSelf, Is.True);
        }

        [TestCase("SendMessage", "ConnectionSocket")]
        [TestCase("SendMessage", "BottomOutputSocket")]
        [TestCase("Conditionals", "ConnectionSocket")]
        [TestCase("Conditionals", "RightOutputSocket")]
        public void StartConnection_ClickingAVisibleSocket_ShowsAnArrowImmediately(
            string block,
            string socket
        )
        {
            OpenEvent();
            Button button = ConnectionSocket(block, socket);
            Assert.That(button.isActiveAndEnabled && button.interactable, Is.True);

            button.onClick.Invoke();

            ContentEventConnector preview = WireSurface()
                .GetComponentInChildren<ContentEventConnector>();
            Mesh mesh = null;
            try
            {
                preview.Rebuild(CanvasUpdate.PreRender);
                mesh = preview.canvasRenderer.GetMesh();
                Assert.That(mesh.vertexCount, Is.GreaterThan(0));
            }
            finally
            {
                if (mesh != null)
                    Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void OnPointerClick_SequenceOutputConnectedToUnconnectedCard_InsertsItAfterTheSource()
        {
            OpenEvent();
            DropBlock("RollOutcome");

            ConnectionSocket("SendMessage", "BottomOutputSocket").onClick.Invoke();
            ClickWireTarget("RollOutcome");
            SelectTab("Advanced");

            XElement actions = XElement.Parse(XmlInput.text).Element("Actions");
            Assert.That(
                actions.Element("SendMessage").ElementsAfterSelf().First().Name.LocalName,
                Is.EqualTo("RollOutcome")
            );
        }

        [Test]
        public void OnPointerClick_BranchOutputConnectedToUnconnectedCard_OffersItsChildSlots()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            XElement actions = xml.Element("Actions");
            actions.Add(
                new XElement(
                    "If",
                    new XElement("Conditionals"),
                    new XElement("Actions", new XElement(actions.Element("SetNodeState")))
                )
            );
            XmlInput.text = xml.ToString();
            SelectTab("General");
            DropBlock("RollOutcome");

            ConnectionSocket("If", "RightOutputSocket").onClick.Invoke();
            ClickWireTarget("RollOutcome");
            Choose("Else · If false");
            SelectTab("Advanced");

            Assert.That(
                XElement
                    .Parse(XmlInput.text)
                    .Descendants("If")
                    .Single()
                    .Element("Else")
                    ?.Element("RollOutcome"),
                Is.Not.Null
            );
        }

        [Test]
        public void OnPointerClick_DisconnectedEventConditions_ReconnectsAtTheRootSlot()
        {
            OpenEvent();
            XElement conditions = Card("Conditionals").Node;

            StartWire("Conditionals");
            ClickWireBackground();
            Assert.That(Card("Conditionals").Node.Parent, Is.Null);
            ConnectionSocket("Activation", "BottomOutputSocket").onClick.Invoke();
            ClickWireTarget("Conditionals");
            SelectTab("Advanced");

            Assert.That(
                XNode.DeepEquals(XElement.Parse(XmlInput.text).Element("Conditionals"), conditions),
                Is.True
            );
        }

        [Test]
        public void OnPointerMove_PickedUpInput_ArrowPointsIntoItsSocket()
        {
            OpenEvent();
            StartWire("SetNodeState");
            PointerEventData pointer = WirePointer("SendMessage");
            Editor.GetComponentInChildren<ContentEventCanvasView>().OnPointerMove(pointer);
            ContentEventConnector preview = WireSurface()
                .GetComponentInChildren<ContentEventConnector>();
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                preview.rectTransform,
                pointer.position,
                pointer.enterEventCamera,
                out Vector2 freeEnd
            );
            Vector2 input = preview.rectTransform.InverseTransformPoint(
                Card("SetNodeState").ConnectionPoint
            );
            Mesh mesh = null;
            try
            {
                preview.Rebuild(CanvasUpdate.PreRender);
                mesh = preview.canvasRenderer.GetMesh();
                Vector3[] vertices = mesh.vertices;
                Vector2 arrow = vertices[^3] - (vertices[^2] + vertices[^1]) * 0.5f;

                Assert.That(Vector2.Dot(arrow, input - freeEnd), Is.GreaterThan(0));
            }
            finally
            {
                if (mesh != null)
                    Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void OnPointerClick_IncompatibleCardClicked_KeepsTheWireActive()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");

            ClickWireTarget("Any");

            Assert.That(WireSurface().activeInHierarchy, Is.True);
        }

        [Test]
        public void TryCancel_WireActive_ReleasesTheCanvasForSelection()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");

            Editor.TryCancel();

            Assert.That(WireSurface().activeInHierarchy, Is.False);
        }

        [Test]
        public void UndoText_MixedCardDeletion_RestoresBothCards()
        {
            OpenEvent();
            DropBlock("RollOutcome");
            Vector2 loose = ((RectTransform)Card("RollOutcome").transform).anchoredPosition;
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .SetSelection(Card("SetNodeState").Node, Card("RollOutcome").Node);

            Assert.That(PressDelete(), Is.True);
            ClickConfirmation("Delete");

            Assert.That(view.UndoText(), Is.True);
            Assert.That(Card("SetNodeState").Node.Parent?.Name.LocalName, Is.EqualTo("Actions"));
            Assert.That(Card("RollOutcome").Node.Parent, Is.Null);
            Assert.That(
                ((RectTransform)Card("RollOutcome").transform).anchoredPosition,
                Is.EqualTo(loose)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderProject_RevertingAnAppliedConnection_RestoresTheLooseCard(bool undo)
        {
            ContentPackEditorRecord record = OpenEvent();
            XElement source = record.Element.Descendants("SetDisplayStatus").Single();
            SaveParkedMessageSetting(
                record,
                "Actions",
                new XElement("SetDisplayName", source.Attributes(), source.Nodes())
            );
            ReopenEvent(record);
            StartWire("SetDisplayName");
            ClickWireTarget("SendMessage");
            Click("ApplyXml");
            Assert.That(
                record
                    .Catalog.Records.Single(item => item.Key == record.Key)
                    .Element.Descendants("SetDisplayName"),
                Is.Not.Empty
            );

            if (undo)
                Assert.That(project.Undo(), Is.True);
            else
                workspace.DiscardChanges();
            workspace.RenderProject(project, assets);
            ReopenEvent(FirstEvent());

            Assert.That(Card("SetDisplayName").Node.Parent, Is.Null);
            Assert.That(view.CheckEventConnections(), Is.False);
        }

        [Test]
        public void ApplyEvent_OnlyLooseCardStateChanged_AcceptsTheDraft()
        {
            ContentPackEditorRecord record = OpenEvent();
            DropBlock("RollOutcome");
            StartWire("RollOutcome");
            ClickWireTarget("SendMessage");
            ClickBlock("RollOutcome");
            Assert.That(PressDelete(), Is.True);
            Assert.That(view.CanUndoText, Is.True);

            Click("ApplyXml");

            Assert.That(view.CanUndoText, Is.False);
            ReopenEvent(record);
            Assert.That(view.CheckEventConnections(), Is.True);
        }

        [Test]
        public void Show_MessageSubjectEditedInAdvanced_KeepsTheCardPosition()
        {
            OpenEvent();
            Vector2 moved = DragCard("SendMessage").After;
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Descendants("Subject").Single().Value = "Edited in Advanced";
            XmlInput.text = xml.ToString();

            SelectTab("General");

            Assert.That(
                ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                Is.EqualTo(moved)
            );
        }

        [Test]
        public void UndoText_InspectorFieldEdited_KeepsTheCardPosition()
        {
            OpenEvent();
            Vector2 moved = DragCard("SendMessage").After;
            ClickBlock("SendMessage");
            Field("Subject").onEndEdit.Invoke("Edited from the inspector");

            Assert.That(view.UndoText(), Is.True);

            Assert.That(
                ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                Is.EqualTo(moved)
            );
        }

        [Test]
        public void ApplyEvent_RenamingEventFromItsCanvas_KeepsTheCardPosition()
        {
            ContentPackEditorRecord record = OpenEvent();
            Vector2 moved = DragCard("SendMessage").After;
            var canvas = Editor.GetComponentInChildren<ContentEventCanvasView>();
            canvas.OnPointerClick(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerCurrentRaycast = new RaycastResult { gameObject = canvas.gameObject },
                }
            );
            string renamed = record.ID + "-renamed";
            Field("InstanceID").onEndEdit.Invoke(renamed);

            Click("ApplyXml");
            ReopenEvent(record.Catalog.Records.Single(item => item.ID == renamed));

            Assert.That(
                ((RectTransform)Card("SendMessage").transform).anchoredPosition,
                Is.EqualTo(moved)
            );
        }

        [Test]
        public void Show_HeadquartersMessageRecipientPicker_OffersBothFactionBindings()
        {
            OpenEvent();
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Schedule")
                .ReplaceWith(
                    XElement.Parse(
                        "<Triggers><HeadquartersLost><Bindings>"
                            + "<Bind Argument='Defender' As='defender'/>"
                            + "<Bind Argument='Attacker' As='attacker'/>"
                            + "<Bind Argument='Outcome' As='outcome'/>"
                            + "<Bind Argument='Planet' As='planet'/>"
                            + "</Bindings></HeadquartersLost></Triggers>"
                    )
                );
            xml.Descendants("SendMessage")
                .Single()
                .SetAttributeValue("RecipientFactionBinding", "defender");
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("SendMessage");

            TMP_Dropdown picker = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-RecipientFactionBinding")
                .GetComponentInChildren<TMP_Dropdown>();

            Assert.That(
                picker.options.Skip(1).Select(option => option.text),
                Is.EquivalentTo(new[] { "defender", "attacker" })
            );
        }

        [Test]
        public void Show_MessageRecipientPicker_ExcludesNumericBindings()
        {
            OpenEvent();
            WriteRecipientBindingDraft("factionId");
            SelectTab("General");
            ClickBlock("SendMessage");

            TMP_Dropdown picker = Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-RecipientFactionBinding")
                .GetComponentInChildren<TMP_Dropdown>();

            Assert.That(
                picker.options.Skip(1).Select(option => option.text),
                Is.EqualTo(new[] { "factionId" })
            );
        }

        [Test]
        public void ApplyEvent_NumericRecipientBindingFromAdvanced_RejectsTheDraft()
        {
            ContentPackEditorRecord record = OpenEvent();
            WriteRecipientBindingDraft("number");

            Click("ApplyXml");

            Assert.That(
                record
                    .Catalog.Records.Single(item => item.Key == record.Key)
                    .Element.Descendants("SendMessage")
                    .Single()
                    .Attribute("RecipientFactionBinding"),
                Is.Null
            );
            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(label =>
                        label.text.Contains(
                            "recipient binding 'number' must refer to a binding that supplies text"
                        )
                    ),
                Is.True
            );
        }

        [Test]
        public void OnDrag_WorkspaceIsNarrow_MovesTheCardOnTheCanvas()
        {
            view.ZoomContent(0.75f);
            OpenEvent();

            var positions = DragCard("SendMessage");

            Assert.That(Card("SendMessage").isActiveAndEnabled, Is.True);
            Assert.That(positions.After, Is.Not.EqualTo(positions.Before));
        }

        [Test]
        public void Show_InvalidMessageArtwork_KeepsTheCardAndItsEditorUsable()
        {
            OpenEvent();
            SetMessageDraft(message =>
                message
                    .Element("BackgroundImage")
                    .ReplaceWith(
                        new XElement("BackgroundImage", new XAttribute("Path", "/local.png"))
                    )
            );

            Choose("+ Background image");

            Assert.That(
                (string)Card("SendMessage").Node.Element("BackgroundImage").Attribute("Path"),
                Is.EqualTo("/local.png")
            );
            Assert.That(Field("Path").text, Is.EqualTo("/local.png"));
        }

        [Test]
        public void OnClick_RemovingTheLastConditionInAnAllGroup_ConfirmsBeforeRemoval()
        {
            OpenEvent();
            SetMessageDraft(message =>
            {
                message.Element("BodySections")?.Remove();
                message.Add(
                    XElement.Parse(
                        "<BodySections><Section><Text>Report</Text><Conditionals><All>"
                            + "<IsCaptured OfficerInstanceID='officer'/>"
                            + "</All></Conditionals></Section></BodySections>"
                    )
                );
            });
            Choose("+ Paragraph 1");
            Choose("+ All of these conditions");
            Choose("+ Is captured");

            Choose("- Is captured", "Add");

            Assert.That(
                view.GetComponentInChildren<ActionDialogView>()
                    .GetComponentsInChildren<TMP_Text>()
                    .Select(label => label.text),
                Does.Contain("This paragraph will appear every time the message is sent.")
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Show_ChangingAScopedSchedule_ResolvesConfirmationBeforeReplacingIt(bool accept)
        {
            OpenEvent();
            SelectActivation("At a fixed interval");
            Field("Ticks").onEndEdit.Invoke("20");
            Choose("Run for each", "Add");
            Choose("Target selector", "Add");
            Choose("Select planets");
            Field("As").onEndEdit.Invoke("planet");

            SelectActivation("Gameplay triggers");
            ClickConfirmation(accept ? "Change" : "Cancel");
            SelectTab("Advanced");

            XElement xml = XElement.Parse(XmlInput.text);
            Assert.That(xml.Element("ForEach") != null, Is.EqualTo(!accept));
            Assert.That(xml.Element("Schedule") != null, Is.EqualTo(!accept));
            Assert.That(xml.Element("Triggers") != null, Is.EqualTo(accept));
        }

        [Test]
        public void HandleKeyboardShortcut_DeletingADetachedMessage_ConfirmsAllItsBlocks()
        {
            OpenEvent();
            StartWire("SendMessage");
            ClickWireBackground();

            Assert.That(PressDelete(), Is.True);

            Assert.That(view.GetComponentInChildren<ActionDialogView>(), Is.Not.Null);
            Assert.That(Card("SendMessage").Node.Element("BackgroundImage"), Is.Not.Null);
        }

        /// <summary>
        /// Gives a message draft one text result binding and one numeric binding.
        /// </summary>
        /// <param name="recipient">The binding used in the message.</param>
        private void WriteRecipientBindingDraft(string recipient)
        {
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            xml.Element("Schedule")
                .ReplaceWith(
                    XElement.Parse(
                        "<Triggers><DuelCompleted><Bindings>"
                            + "<Bind Argument='FirstOfficerOwnerInstanceID' As='factionId'/>"
                            + "</Bindings></DuelCompleted></Triggers>"
                    ),
                    XElement.Parse(
                        "<Bindings><Bind As='number'><RollDouble Minimum='0' Maximum='1'/></Bind></Bindings>"
                    )
                );
            xml.Descendants("SendMessage")
                .Single()
                .SetAttributeValue("RecipientFactionBinding", recipient);
            XmlInput.text = xml.ToString();
        }

        /// <summary>
        /// Delivers a deletion shortcut through the workspace.
        /// </summary>
        /// <param name="key">The key pressed.</param>
        /// <returns>Whether the workspace handled the shortcut.</returns>
        private bool PressDelete(KeyCode key = KeyCode.Delete) =>
            view.HandleKeyboardShortcut(new Event { type = EventType.KeyDown, keyCode = key });

        /// <summary>
        /// Selects another event before returning to the requested event.
        /// </summary>
        /// <param name="record">The event to reopen.</param>
        private void ReopenEvent(ContentPackEditorRecord record)
        {
            SelectRecord(record.Catalog.Records.First(other => other.Key != record.Key));
            SelectRecord(record.Catalog.Records.Single(other => other.Key == record.Key));
        }

        /// <summary>
        /// Finds a visible canvas card by its element name.
        /// </summary>
        /// <param name="name">The name used to identify the card.</param>
        /// <returns>The matching canvas card.</returns>
        private ContentEventCard Card(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventCard>()
                .Single(card => card.name == "EventBlock-" + name);

        /// <summary>
        /// Opens the event's normal inspector for a nested condition group.
        /// </summary>
        /// <param name="expandCanvas">Whether to show the child cards for hover checks.</param>
        /// <returns>The inspector rows from top to bottom.</returns>
        private SortableRowView[] OpenConditionGroup(bool expandCanvas = false)
        {
            OpenEvent();
            if (expandCanvas)
                Click("CanvasExpandAll");
            ClickBlock("Any");
            Canvas.ForceUpdateCanvases();
            return Editor
                .GetComponentsInChildren<SortableRowView>()
                .OrderByDescending(row => row.Rect.anchoredPosition.y)
                .ToArray();
        }

        /// <summary>
        /// Creates a pointer at the row's drag grip.
        /// </summary>
        /// <param name="row">The inline row to pick up.</param>
        /// <returns>The starting pointer for a drag.</returns>
        private static PointerEventData OnGrip(SortableRowView row)
        {
            Vector2 start = RectCenter(row.Grip.rectTransform);
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = start,
                pressPosition = start,
                pointerPressRaycast = new RaycastResult { gameObject = row.Grip.gameObject },
            };
        }

        /// <summary>
        /// Finds the center of an interactive rectangle in screen coordinates.
        /// </summary>
        /// <param name="rect">The rectangle receiving the pointer.</param>
        /// <returns>The location for the pointer event.</returns>
        private static Vector2 RectCenter(RectTransform rect) =>
            RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));

        /// <summary>
        /// Drops a palette item onto the canvas as an unconnected card.
        /// </summary>
        /// <param name="name">The dropped block's element name.</param>
        private void DropBlock(string name)
        {
            ContentEventPaletteButton item = PaletteItem(name);
            PointerEventData pointer = PalettePointer();
            item.OnBeginDrag(pointer);
            item.OnEndDrag(pointer);
        }

        /// <summary>
        /// Finds the visible palette entry for a block.
        /// </summary>
        /// <param name="name">The entry's element name.</param>
        /// <returns>The matching palette entry.</returns>
        private ContentEventPaletteButton PaletteItem(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventPaletteButton>()
                .Single(button => button.name == "Palette-" + name);

        /// <summary>
        /// Creates the pointer event used to drop a block inside the canvas.
        /// </summary>
        /// <returns>A left-button pointer near the lower-right edge.</returns>
        private PointerEventData PalettePointer()
        {
            RectTransform viewport = (RectTransform)
                Editor.GetComponentInChildren<ContentEventCanvasViewport>().transform;
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    viewport.TransformPoint(
                        new Vector2(viewport.rect.xMax - 100f, viewport.rect.yMin + 60f)
                    )
                ),
            };
        }

        /// <summary>
        /// Finds a visible connection socket on a card.
        /// </summary>
        /// <param name="block">The card's element name.</param>
        /// <param name="socket">The authored socket name.</param>
        /// <returns>The matching socket button.</returns>
        private Button ConnectionSocket(string block, string socket = "ConnectionSocket") =>
            Card(block).GetComponentsInChildren<Button>().Single(button => button.name == socket);

        /// <summary>
        /// Picks up a card's incoming wire through its socket.
        /// </summary>
        /// <param name="source">The source card's element name.</param>
        private void StartWire(string source) => ConnectionSocket(source).onClick.Invoke();

        /// <summary>
        /// Clicks a card while holding a wire.
        /// </summary>
        /// <param name="target">The target card's element name.</param>
        private void ClickWireTarget(string target) =>
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .OnPointerClick(WirePointer(target));

        /// <summary>
        /// Clicks empty canvas space while holding a wire.
        /// </summary>
        private void ClickWireBackground()
        {
            var viewport = (RectTransform)
                Editor.GetComponentInChildren<ContentEventCanvasViewport>().transform;
            Editor
                .GetComponentInChildren<ContentEventCanvasView>()
                .OnPointerClick(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                        position = RectTransformUtility.WorldToScreenPoint(
                            null,
                            viewport.TransformPoint(
                                new Vector2(viewport.rect.xMin + 4f, viewport.rect.yMax - 4f)
                            )
                        ),
                        pointerCurrentRaycast = new RaycastResult { gameObject = WireSurface() },
                    }
                );
        }

        /// <summary>
        /// Opens the canvas link from an unconnected-card validation error.
        /// </summary>
        private void OpenConnectionErrorLink() =>
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();

        /// <summary>
        /// Locates the overlay that receives wire clicks.
        /// </summary>
        /// <returns>The surface that owns the wire preview and pointer input.</returns>
        private GameObject WireSurface() =>
            Editor
                .GetComponentsInChildren<Image>(true)
                .Single(image => image.name == "ConnectionSurface")
                .gameObject;

        /// <summary>
        /// Creates a wire pointer event at the center of a target card.
        /// </summary>
        /// <param name="target">The target card's element name.</param>
        /// <returns>The pointer with the wire overlay as its raycast hit.</returns>
        private PointerEventData WirePointer(string target)
        {
            RectTransform card = (RectTransform)Card(target).transform;
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    card.TransformPoint(card.rect.center)
                ),
                pointerCurrentRaycast = new RaycastResult { gameObject = WireSurface() },
            };
        }

        /// <summary>
        /// Drags a canvas card and returns both positions.
        /// </summary>
        /// <param name="name">The displayed block's element name.</param>
        /// <returns>The initial and final graph positions.</returns>
        private (Vector2 Before, Vector2 After) DragCard(string name)
        {
            ContentEventCard card = Card(name);
            RectTransform rect = (RectTransform)card.transform;
            Vector2 before = rect.anchoredPosition;
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.position),
            };

            card.OnPointerDown(pointer);
            card.OnBeginDrag(pointer);
            pointer.position += new Vector2(40, 25);
            card.OnDrag(pointer);
            card.OnEndDrag(pointer);

            return (before, rect.anchoredPosition);
        }

        /// <summary>
        /// Finds rows in the right-side inspector.
        /// </summary>
        /// <returns>The active inspector rows.</returns>
        private ContentEventEditorRow[] InspectorRows() =>
            Editor
                .GetComponentsInChildren<ScrollAreaLayout>()
                .Single(scroll => scroll.name == "BlockFields")
                .GetComponentsInChildren<ContentEventEditorRow>();

        /// <summary>
        /// Reads the displayed title of one inspector row.
        /// </summary>
        /// <param name="row">The row carrying the title.</param>
        /// <returns>The visible caption.</returns>
        private static string InspectorCaption(ContentEventEditorRow row) =>
            row.GetComponentsInChildren<TMP_Text>().Single(text => text.name == "Title").text;

        /// <summary>
        /// Checks that the explanation is attached to its heading and only appears on hover.
        /// </summary>
        /// <param name="caption">The visible heading.</param>
        /// <returns>The guidance bound to its help marker.</returns>
        private string HeadingHelp(string caption)
        {
            var row = InspectorRows().Single(item => InspectorCaption(item) == caption);
            var title = row.GetComponentsInChildren<TMP_Text>()
                .Single(text => text.name == "Title");
            var marker = title.GetComponentInChildren<HelpTooltipView>();
            Assert.IsNotNull(marker);
            string guidance = new UnityEditor.SerializedObject(marker)
                .FindProperty("text")
                .stringValue;
            Assert.That(
                Editor.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Does.Not.Contain(guidance)
            );
            return guidance;
        }

        /// <summary>
        /// Activates an inspector row or its command button.
        /// </summary>
        /// <param name="caption">The row's visible title.</param>
        /// <param name="buttonName">The row button to click.</param>
        private void Choose(string caption, string buttonName = "RowSurface") =>
            InspectorRows()
                .Single(row => InspectorCaption(row) == caption)
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == buttonName)
                .onClick.Invoke();

        /// <summary>
        /// Selects an authored event in the fixture project.
        /// </summary>
        /// <returns>The selected event.</returns>
        private ContentPackEditorRecord OpenEvent()
        {
            ContentPackEditorRecord record = FirstEvent();
            SelectRecord(record);
            return record;
        }

        /// <summary>
        /// Locates the first event in the fixture's project.
        /// </summary>
        /// <returns>The record used by the event editor tests.</returns>
        private ContentPackEditorRecord FirstEvent() =>
            project.GetCatalogs().First(catalog => catalog.CanAddEvent).Records.First();

        /// <summary>
        /// Writes existing paragraph data through the Advanced tab before opening the message.
        /// </summary>
        /// <param name="text">The authored paragraph text in sequence order.</param>
        private void SetMessageParagraphs(params string[] text) =>
            SetMessageDraft(message =>
            {
                message.Element("BodySections")?.Remove();
                message.Add(
                    new XElement(
                        "BodySections",
                        text.Select(paragraph => new XElement(
                            "Section",
                            new XElement("Text", paragraph)
                        ))
                    )
                );
            });

        /// <summary>
        /// Seeds an authored message through the Advanced tab and opens the message inspector.
        /// </summary>
        /// <param name="edit">The edit applied to the message draft.</param>
        private void SetMessageDraft(System.Action<XElement> edit)
        {
            SelectTab("Advanced");
            XElement xml = XElement.Parse(XmlInput.text);
            edit(xml.Descendants("SendMessage").Single());
            XmlInput.text = xml.ToString();
            SelectTab("General");
            ClickBlock("SendMessage");
        }

        /// <summary>
        /// Finds the source dropdown for one expanded media setting.
        /// </summary>
        /// <param name="setting">The serialized setting name.</param>
        /// <returns>The active media source dropdown.</returns>
        private TMP_Dropdown MessageSource(string setting) =>
            Editor
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "MessageSource-" + setting);

        /// <summary>
        /// Changes a media source through its visible dropdown.
        /// </summary>
        /// <param name="setting">The serialized setting name.</param>
        /// <param name="option">The displayed source option.</param>
        private void SelectMessageSource(string setting, string option)
        {
            TMP_Dropdown dropdown = MessageSource(setting);
            int index = dropdown.options.FindIndex(item => item.text == option);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), option);
            dropdown.value = index;
        }

        /// <summary>
        /// Clicks a labeled button in the active confirmation prompt.
        /// </summary>
        /// <param name="caption">The visible button label.</param>
        private void ClickConfirmation(string caption)
        {
            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>();
            Assert.That(dialog, Is.Not.Null);
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == caption)
                .onClick.Invoke();
        }

        /// <summary>
        /// Finds the sortable paragraph rows in the current message inspector.
        /// </summary>
        /// <returns>The displayed paragraph rows in order.</returns>
        private SortableRowView[] MessageParagraphRows() =>
            Editor
                .GetComponentsInChildren<SortableRowView>()
                .Where(row => row.ItemID == "Section")
                .ToArray();

        /// <summary>
        /// Seeds a canvas layout containing a setting parked by an earlier editor.
        /// </summary>
        /// <param name="record">The event whose layout stores the setting.</param>
        /// <param name="slot">The saved parent schema path.</param>
        /// <param name="node">The XML attached to the parked setting.</param>
        private void SaveParkedMessageSetting(
            ContentPackEditorRecord record,
            string slot,
            XElement node
        )
        {
            var layout = new ContentEventCanvasLayout(
                project.ProjectRootPath,
                record.Key,
                record.Element
            );
            var catalog = new EventScriptCatalog(
                EventScriptCatalog.LoadSchemas(project.ContentRootPath)
            );
            layout.Bind(new EventScriptAuthoring(catalog, new XElement(record.Element)));
            layout.Staged.Add(node, slot);
            layout.Positions.Add(node, new Vector2(360, -200));
            Assert.That(layout.Save(), Is.True);
        }

        /// <summary>
        /// Finds an editable text field in the selected block.
        /// </summary>
        /// <param name="name">The serialized field name.</param>
        /// <returns>The visible input.</returns>
        private TMP_InputField Field(string name) =>
            Editor
                .GetComponentsInChildren<ContentEventFieldRow>()
                .Single(row => row.name == "EventField-" + name)
                .GetComponentInChildren<TMP_InputField>();

        /// <summary>
        /// Chooses a mode from the activation inspector's dropdown.
        /// </summary>
        /// <param name="caption">The visible activation type.</param>
        private void SelectActivation(string caption)
        {
            ClickBlock("Activation");
            TMP_Dropdown dropdown = Editor
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "EventActivationType");
            int option = dropdown.options.FindIndex(item => item.text == caption);
            Assert.That(option, Is.GreaterThanOrEqualTo(0), caption);
            dropdown.value = option;
        }

        /// <summary>
        /// Invokes a visible authoring command.
        /// </summary>
        /// <param name="name">The authored button name.</param>
        private void Click(string name) =>
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == name)
                .onClick.Invoke();

        /// <summary>
        /// Finds a visible shared inspector tab by its caption.
        /// </summary>
        /// <param name="caption">The tab label.</param>
        /// <returns>The matching tab button.</returns>
        private Button Tab(string caption) =>
            view.GetComponentsInChildren<Button>()
                .Single(button =>
                    button.transform.parent.name == "InspectorTabs"
                    && button.GetComponentInChildren<TMP_Text>().text == caption
                );

        /// <summary>
        /// Opens a shared inspector tab through its button.
        /// </summary>
        /// <param name="caption">The tab label.</param>
        private void SelectTab(string caption) => Tab(caption).onClick.Invoke();

        /// <summary>
        /// Selects an event block through its canvas card.
        /// </summary>
        /// <param name="name">The block's element name.</param>
        private void ClickBlock(string name)
        {
            ContentEventCard card = Card(name);
            PointerEventData click = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };
            card.OnPointerDown(click);
            card.OnPointerClick(click);
        }
    }
}
