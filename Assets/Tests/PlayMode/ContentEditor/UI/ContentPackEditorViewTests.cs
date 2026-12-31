using System.Collections;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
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
        private const string _officerFinder = "Finder window (officers)";
        private const string _hullModel =
            "Pack/Factions/Alliance/Units/CapitalShips/CSAL001/Models/tactical-model";

        [UnityTest]
        public IEnumerator HandleKeyboardShortcut_BrowseSearchHasFocus_KeepsHistoryInSearch()
        {
            EnsureEventSystem();
            var search = OpenBrowseSearch();
            yield return null;
            search.Select();
            search.ActivateInputField();
            yield return null;
            search.text = "fleet";
            search.text = "fleet pack";
            view.UndoRequested += () => Assert.Fail("Search must not undo project edits.");
            view.RedoRequested += () => Assert.Fail("Search must not redo project edits.");

            view.HandleKeyboardShortcut(
                new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Z,
                    command = true,
                }
            );
            Assert.That(search.text, Is.EqualTo("fleet"));
            view.HandleKeyboardShortcut(
                new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Y,
                    control = true,
                }
            );
            Assert.That(search.text, Is.EqualTo("fleet pack"));
            Assert.That(search.isFocused, Is.True);
        }

        [UnityTest]
        public IEnumerator HandleKeyboardShortcut_EscapeWithPublishingTeamsOpen_ClosesOnlyThePicker()
        {
            EnsureEventSystem();
            var team = OpenPublishingTeamPicker();
            yield return null;
            team.Show();
            Assert.That(team.IsExpanded, Is.True);

            view.HandleKeyboardShortcut(
                new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }
            );
            yield return new WaitForSecondsRealtime(team.alphaFadeSpeed);
            yield return null;

            Assert.That(team.isActiveAndEnabled && !team.IsExpanded, Is.True);
        }

        [UnityTest]
        public IEnumerator ZoomContent_NewProjectWindowResized_FitsTheFormAndRestoresZoom()
        {
            var canvas = (RectTransform)view.transform;
            var dialog = view.GetComponentInChildren<ContentEditorPackDialogView>(true);
            dialog.Show();
            view.ZoomContent(0.5f);
            var panel = (RectTransform)dialog.transform.Find("Panel");
            dialog
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddOn")
                .onClick.Invoke();
            dialog
                .GetComponentsInChildren<MenuDropdown>()
                .Single(item => item.name == "ModType")
                .value = 1;
            dialog.ShowError("Choose a different folder.");
            canvas.sizeDelta = new Vector2(900, 640);
            yield return null;

            Assert.That(
                panel.rect.height * panel.localScale.y,
                Is.LessThanOrEqualTo(canvas.rect.height)
            );
            Assert.That(
                panel.rect.width * panel.localScale.x,
                Is.LessThanOrEqualTo(canvas.rect.width)
            );
            canvas.sizeDelta = new Vector2(1800, 1300);
            yield return null;
            Assert.That(panel.localScale.x, Is.EqualTo(1.5f).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator Components_PreviewUsesTheAuthoredSuperlaserAndReportsInvalidSettings()
        {
            RequireGraphics();
            ContentPackEditorRecord station = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip");
            ContentPackEditorDocument roster = station.Catalog.Document;
            XDocument document = XDocument.Parse(roster.Text);
            XElement ship = document
                .Root.Elements("CapitalShip")
                .Single(record => (string)record.Element("TypeID") == station.ID);
            ship.Element("Model")?.Remove();
            ship.Add(
                new XElement(
                    "Model",
                    new XElement(
                        "BillboardImagePath",
                        "Pack/Factions/Empire/Units/CapitalShips/CSEM015/tactical-billboard"
                    )
                )
            );
            ship.Element("Superlaser")?.Remove();
            ship.Add(
                XElement.Parse(
                    "<Superlaser><MuzzleOffset X='0' Y='0.22' Z='-0.18'/><Beam><ColorHex>#00FF00</ColorHex></Beam></Superlaser>"
                )
            );
            project.SetDocumentText(roster, document.ToString());
            string authored = roster.Text;
            Button preview = OpenComponents();
            for (int frame = 0; frame < 60 && !preview.gameObject.activeInHierarchy; frame++)
                yield return null;
            Assert.IsTrue(preview.gameObject.activeInHierarchy && preview.interactable);
            Assert.That(
                view.GetComponentsInChildren<ContentEditorComponentRowView>()
                    .Any(row => row.GetComponentInChildren<TMP_Text>().text == "Superlaser"),
                Is.True
            );
            Assert.That(preview.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Test Fire"));
            MeshRenderer billboard = view.GetComponentsInChildren<MeshRenderer>()
                .Single(renderer => renderer.name == "Preview billboard");

            preview.onClick.Invoke();

            MeshRenderer beam = view.GetComponentsInChildren<MeshRenderer>()
                .Single(renderer => renderer.name == "Beam geometry");
            Assert.That(beam.sharedMaterial.color, Is.EqualTo(Color.green));
            Assert.That(beam.gameObject.layer, Is.EqualTo(billboard.gameObject.layer));
            Vector3 muzzle =
                (beam.transform.position - billboard.transform.position)
                / billboard.transform.localScale.x;
            Assert.That(muzzle.x, Is.Zero.Within(0.001f));
            Assert.That(muzzle.y, Is.EqualTo(0.22f).Within(0.001f));
            Assert.That(muzzle.z, Is.EqualTo(-0.18f).Within(0.001f));
            Assert.That(roster.Text, Is.EqualTo(authored));

            ship.Element("Superlaser").Add(new XElement("UnknownSetting"));
            project.SetDocumentText(roster, document.ToString());
            preview = OpenComponents();
            for (int frame = 0; frame < 60 && !preview.gameObject.activeInHierarchy; frame++)
                yield return null;
            Assert.IsTrue(preview.gameObject.activeInHierarchy && preview.interactable);
            string validationError = null;
            view.GetComponentInChildren<ContentEditorFormView>().ValidationFailed += message =>
                validationError = message;

            preview.onClick.Invoke();

            Assert.That(validationError, Does.Contain("Unknown element 'UnknownSetting'"));

            Button OpenComponents()
            {
                workspace.RenderProject(project, assets);
                SelectRecord(
                    project
                        .GetCatalogs()
                        .Single(catalog => catalog.Document == roster)
                        .Records.Single(record => record.ID == station.ID)
                );
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "ComponentsTab")
                    .onClick.Invoke();
                return view.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "PreviewWeapon");
            }
        }

        [UnityTest]
        public IEnumerator Components_PointerControlsRemainUsableAcrossFrames()
        {
            ContentPackEditorCatalog roster = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Capital ships");
            XDocument document = XDocument.Parse(roster.Document.Text);
            XElement ship = document.Root.Elements("CapitalShip").First();
            ship.Element("Components")
                .Element("Hardpoints")
                .ReplaceWith(
                    XElement.Parse(
                        "<Hardpoints><Hardpoint ComponentID='bow'/><Hardpoint ComponentID='port'>"
                            + "<FacingDegrees>270</FacingDegrees></Hardpoint></Hardpoints>"
                    )
                );
            ship.Element("Model")?.Remove();
            project.SetDocumentText(roster.Document, document.ToString());
            workspace.RenderProject(project, assets);
            SelectRecord(
                project
                    .GetCatalogs()
                    .First(catalog => catalog.Document == roster.Document)
                    .Records.First()
            );
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ComponentsTab")
                .onClick.Invoke();
            yield return null;

            GameObject testEvents =
                EventSystem.current == null
                    ? new GameObject("Component events", typeof(EventSystem))
                    : null;
            try
            {
                TMP_Dropdown filter = view.GetComponentsInChildren<TMP_Dropdown>()
                    .Single(dropdown => dropdown.name == "ComponentFilter");
                PointerEventData pointer = new(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                };
                filter.OnPointerClick(pointer);
                Assert.IsTrue(filter.IsExpanded);
                yield return null;
                Assert.IsTrue(
                    filter.IsExpanded,
                    "The component filter must survive an idle frame."
                );
                filter.Hide();
                filter.value = 1;
                view.GetComponentsInChildren<ContentEditorComponentRowView>()
                    .Single(row => row.Index == 1)
                    .OnPointerDown(pointer);
                view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "MountPanel")
                    .onClick.Invoke();
                yield return null;

                TMP_Dropdown attachment = view.GetComponentsInChildren<CollectionEditorView>()
                    .Single(control => control.name == "ComponentAttachment")
                    .GetComponentInChildren<TMP_Dropdown>();
                Assert.That(attachment.options, Has.Count.EqualTo(1));
                attachment.OnPointerClick(pointer);
                Assert.IsTrue(attachment.IsExpanded);
                yield return null;
                Assert.IsTrue(
                    attachment.IsExpanded,
                    "The attachment picker must survive an idle frame."
                );
                attachment.Hide();

                Button add = view.GetComponentsInChildren<Button>()
                    .Single(button => button.name == "AddShipComponent");
                add.OnPointerDown(pointer);
                yield return null;
                add.OnPointerUp(pointer);
                add.OnPointerClick(pointer);
                yield return null;
                view.GetComponentsInChildren<ContextMenuCommandView>()
                    .Single(command =>
                        command.GetComponentInChildren<TMP_Text>().text == "Hardpoint"
                    )
                    .OnPointerClick(pointer);
                XElement[] hardpoints = XElement
                    .Parse(roster.Document.Text)
                    .Elements("CapitalShip")
                    .First()
                    .Descendants("Hardpoint")
                    .ToArray();
                Assert.That(hardpoints, Has.Length.EqualTo(3));
                Assert.That((float)hardpoints.Last().Element("FacingDegrees"), Is.EqualTo(270f));

                Button addBank = view.GetComponentsInChildren<Button>()
                    .Single(button =>
                        button.GetComponentInChildren<TMP_Text>()?.text == "Add bank"
                    );
                addBank.OnPointerDown(pointer);
                yield return null;
                addBank.OnPointerUp(pointer);
                addBank.OnPointerClick(pointer);
                Assert.That(
                    XElement
                        .Parse(roster.Document.Text)
                        .Elements("CapitalShip")
                        .First()
                        .Descendants("Hardpoint")
                        .Last()
                        .Element("Banks")
                        .Elements("Bank")
                        .Count(),
                    Is.EqualTo(2)
                );
            }
            finally
            {
                if (testEvents != null)
                    Object.Destroy(testEvents);
            }
        }

        [UnityTest]
        public IEnumerator RenderProject_ReloadingHull_KeepsClearBoundsInPlace()
        {
            OpenModelTab();
            view.ImportRequested += field => project.SetField(field, _hullModel);
            FindButton("ChangeModel").onClick.Invoke();
            yield return ReloadHullPreview();
            FindButton("AddBounds").onClick.Invoke();
            var position = FindButton("ClearBounds").transform.localPosition;

            workspace.RenderProject(project, assets);

            Assert.That(FindButton("ClearBounds").transform.localPosition, Is.EqualTo(position));
            Assert.That(FindButton("ShowBounds").interactable, Is.False);
            Assert.That(FindButton("FitBounds").interactable, Is.False);
        }

        [UnityTest]
        public IEnumerator RenderProject_UndoingFirstModel_RestoresBillboardControls()
        {
            OpenModelTab(billboardOnly: true);
            FindButton("AddBounds").onClick.Invoke();
            var position = FindButton("ClearBounds").transform.localPosition;
            var model = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field?.MemberName == "ModelPath")
                .Field;
            project.SetField(model, _hullModel);
            yield return ReloadHullPreview();
            Assert.That(FindButton("FitBounds").interactable, Is.True);

            Assert.That(project.Undo(), Is.True);
            workspace.RenderProject(project, assets);

            Assert.That(FindButton("ClearBounds").transform.localPosition, Is.EqualTo(position));
            Assert.That(
                view.GetComponentsInChildren<Button>().Select(button => button.name),
                Has.None.EqualTo("FitBounds")
            );
        }

        [UnityTest]
        public IEnumerator RenderProject_FighterPreviewLoadsAfterImport_KeepsSpriteListInPlace(
            [Values(false, true)] bool portrait,
            [Values(false, true)] bool firstSprite,
            [Values(false, true)] bool withModel
        )
        {
            ((RectTransform)view.transform).sizeDelta = portrait
                ? new Vector2(900, 960)
                : new Vector2(1280, 720);
            if (!portrait)
                view.ZoomContent(0.5f);
            yield return CheckSpriteImport(firstSprite, withModel);
        }

        [UnityTest]
        public IEnumerator RenderProject_WrappedModelActions_KeepFirstSpriteImportInPlace()
        {
            ((RectTransform)view.transform).sizeDelta = new Vector2(780, 1846);
            view.ZoomContent(0.45f);
            yield return CheckSpriteImport(firstSprite: true, withModel: true);
        }

        [UnityTest]
        public IEnumerator RenderProject_VisibleInterfacePage_ShowsARenderedThumbnail()
        {
            RequireGraphics();

            const string themePath = "Shared/Strategy/UI/Neutral/theme.xml";
            ContentPackEditorDocument neutral = project.Documents.Single(document =>
                document.Address == "Pack/" + themePath
            );
            XElement mapFilters = XDocument
                .Load(Path.Combine(TestContent.Pack.PackRootPath, themePath))
                .Descendants(nameof(FactionTheme.GalacticInformationDisplay))
                .Single();
            XDocument document = XDocument.Parse(neutral.Text);
            XElement theme = document.Descendants(nameof(FactionTheme)).Single();
            theme.Element(mapFilters.Name)?.Remove();
            theme.Add(mapFilters);
            project.SetDocumentText(neutral, document.ToString());
            workspace.RenderProject(project, assets);

            TMP_InputField search = GetSidebarSearch();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            var pages = navigation.Find("interfaces").Children;
            Assert.That(
                pages.Select(page => page.Caption),
                Does.Contain("Finder window (encyclopedia)")
                    .And.Contain("Galactic information display")
                    .And.Contain("Construction window")
            );
            foreach (ContentEditorTreeNode page in pages)
            {
                search.text = page.Caption;
                for (int frame = 0; frame < 4; frame++)
                    yield return null;

                Texture thumbnail = GetThumbnail(page.Caption, page.Key);
                Assert.That(thumbnail, Is.Not.Null, page.Caption);
                Assert.That(HasVisiblePixels(thumbnail), Is.True, page.Caption);
            }
        }

        [UnityTest]
        public IEnumerator RenderProject_MessageDefinition_ShowsTheDefaultArtworkInItsRow()
        {
            var record = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(item => item.Kind == "MessageDefinition");
            const string address = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            XDocument xml = XDocument.Parse(record.Catalog.Document.Text);
            XElement message = xml.Descendants("MessageDefinition").First();
            const string id = "MESSAGE_SIDEBAR_TEST";
            const string caption = "Sidebar message test";
            message.SetElementValue("InstanceID", id);
            message.SetElementValue("DisplayName", caption);
            message.Element("BackgroundImage")?.Remove();
            message.Element("ImagePaths")?.Remove();
            message.Add(new XElement("BackgroundImage", new XAttribute("Path", address)));
            project.SetDocumentText(record.Catalog.Document, xml.ToString());
            workspace.RenderProject(project, assets);
            Texture expected = assets.GetTexture(address);

            GetSidebarSearch().text = id;
            for (int frame = 0; frame < 4; frame++)
                yield return null;

            Assert.That(expected, Is.Not.Null);
            Assert.That(GetThumbnail(caption), Is.SameAs(expected));
        }

        [UnityTest]
        public IEnumerator RenderProject_EventRow_ShowsItsThumbnailAndSkipsTheOverflowTooltip()
        {
            ContentPackEditorCatalog events = project
                .GetCatalogs()
                .First(catalog => catalog.CanAddEvent);
            XDocument xml = XDocument.Parse(events.Document.Text);
            const string address = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            const string id = "EVENT_SIDEBAR_TEST";
            xml.Root.Add(
                new XElement(
                    "GameEvent",
                    new XElement("InstanceID", id),
                    new XElement(
                        "Actions",
                        new XElement(
                            "SendMessage",
                            new XAttribute("RecipientFactionInstanceID", "FNALL1"),
                            new XElement("BackgroundImage", new XAttribute("Path", address))
                        )
                    )
                )
            );
            project.SetDocumentText(events.Document, xml.ToString());
            workspace.RenderProject(project, assets);
            Texture expected = assets.GetTexture(address);

            GetSidebarSearch().text = id;
            for (int frame = 0; frame < 4; frame++)
                yield return null;

            Assert.That(expected, Is.Not.Null);
            Assert.That(GetThumbnail(id), Is.SameAs(expected));
            ContentEditorRecordRowView row =
                view.GetComponentsInChildren<ContentEditorRecordRowView>()
                    .Single(item => item.Node?.Caption == id);
            Assert.That(row.GetComponent<OverflowTextTooltipTrigger>().enabled, Is.False);
        }

        [UnityTest]
        public IEnumerator RenderProject_FinderThumbnailWhileTyping_KeepsSearchFocused()
        {
            RequireGraphics();
            GameObject testEvents =
                EventSystem.current == null
                    ? new GameObject("Search events", typeof(EventSystem))
                    : null;
            EventSystem events = EventSystem.current;
            GameObject previousSelection = events.currentSelectedGameObject;
            try
            {
                TMP_InputField search = GetSidebarSearch();
                events.SetSelectedGameObject(search.gameObject);
                search.ActivateInputField();
                yield return null;
                Assert.That(search.isFocused, Is.True);

                search.text = _officerFinder;
                for (int frame = 0; frame < 4; frame++)
                    yield return null;

                Assert.That(GetThumbnail(_officerFinder), Is.Not.Null);
                Assert.That(events.currentSelectedGameObject, Is.SameAs(search.gameObject));
                Assert.That(search.isFocused, Is.True);
            }
            finally
            {
                events.SetSelectedGameObject(previousSelection);
                if (testEvents != null)
                    Object.Destroy(testEvents);
            }
        }

        [UnityTest]
        public IEnumerator RenderProject_EditOutsideInterfaces_RefreshesFinderThumbnail()
        {
            RequireGraphics();
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            SelectRecord(officer);
            GetSidebarSearch().text = _officerFinder;
            for (int frame = 0; frame < 4; frame++)
                yield return null;
            Texture original = GetThumbnail(_officerFinder);
            Assert.That(original, Is.Not.Null);

            project.SetField(officer.GetField("DisplayName"), "Updated officer name");
            for (int frame = 0; frame < 4; frame++)
                yield return null;

            Texture updated = GetThumbnail(_officerFinder);
            Assert.That(updated, Is.Not.Null);
            Assert.That(updated, Is.Not.SameAs(original));
        }

        [UnityTest]
        public IEnumerator Fit_CardMovedFarAway_KeepsTheCardInsideTheViewport()
        {
            RectTransform viewport = OpenEventCanvas();
            ContentEventCard card = viewport.GetComponentsInChildren<ContentEventCard>().First();
            DragCanvasCard(card, Vector2.Scale(viewport.rect.size, new Vector2(12f, -12f)));

            FitCanvas(viewport);
            yield return new WaitForSecondsRealtime(1f);

            Rect visible = CardRectInViewport(card, viewport);
            Assert.That(viewport.rect.Contains(visible.min), Is.True);
            Assert.That(viewport.rect.Contains(visible.max), Is.True);
        }

        [UnityTest]
        public IEnumerator Fit_TallGraph_KeepsTheBottomCardClearOfTheToolbar()
        {
            RectTransform viewport = OpenEventCanvas();
            ContentEventCard card = viewport.GetComponentsInChildren<ContentEventCard>().First();
            DragCanvasCard(card, new Vector2(0f, -3f * viewport.rect.height));

            FitCanvas(viewport);
            yield return new WaitForSecondsRealtime(1f);

            Rect visible = CardRectInViewport(card, viewport);
            Bounds toolbar = RectTransformUtility.CalculateRelativeRectTransformBounds(
                viewport,
                viewport.Find("CanvasZoom")
            );
            Assert.That(visible.yMin, Is.GreaterThan(toolbar.max.y));
        }

        [UnityTest]
        public IEnumerator Fit_WholeGraphMoved_SettlesAtTheSameZoom()
        {
            RectTransform viewport = OpenEventCanvas();
            RectTransform graph = (RectTransform)viewport.Find("Graph");
            FitCanvas(viewport);
            yield return new WaitForSecondsRealtime(1f);
            float originalScale = graph.localScale.x;

            foreach (ContentEventCard card in viewport.GetComponentsInChildren<ContentEventCard>())
                DragCanvasCard(card, new Vector2(5000f, 5000f));

            FitCanvas(viewport);
            yield return new WaitForSecondsRealtime(1f);

            Assert.That(graph.localScale.x, Is.EqualTo(originalScale).Within(0.0001f));
        }

        [UnityTest]
        public IEnumerator OnScroll_ZoomInAfterFittingALargeGraph_IncreasesByOnePercent()
        {
            RectTransform viewport = OpenEventCanvas();
            ContentEventCard card = viewport.GetComponentsInChildren<ContentEventCard>().First();
            DragCanvasCard(card, Vector2.Scale(viewport.rect.size, new Vector2(12f, -12f)));
            RectTransform graph = (RectTransform)viewport.Find("Graph");
            FitCanvas(viewport);
            yield return new WaitForSecondsRealtime(1f);
            float fittedScale = graph.localScale.x;
            Assert.That(fittedScale, Is.LessThan(0.15f));

            viewport
                .GetComponent<ContentEventCanvasViewport>()
                .OnScroll(
                    new PointerEventData(EventSystem.current)
                    {
                        position = RectTransformUtility.WorldToScreenPoint(
                            null,
                            viewport.TransformPoint(viewport.rect.center)
                        ),
                        scrollDelta = Vector2.up,
                    }
                );
            yield return new WaitForSecondsRealtime(1f);

            Assert.That(graph.localScale.x, Is.EqualTo(fittedScale * 1.01f).Within(0.0001f));
        }

        /// <summary>
        /// Checks the scroll offset and sprite row while the preview reloads after an import.
        /// </summary>
        /// <param name="firstSprite">Whether the selected level starts without sprites.</param>
        /// <param name="withModel">Whether an empty level falls back to a 3D model.</param>
        /// <returns>The frames needed for the old and new previews to settle.</returns>
        private IEnumerator CheckSpriteImport(bool firstSprite, bool withModel)
        {
            var fighter = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Starfighter");
            string image = fighter.GetField("DisplayImagePath").Value;
            SelectRecord(fighter);
            FindButton("ModelTab").onClick.Invoke();
            if (withModel)
            {
                RequireGraphics();
                view.ImportRequested += field => project.SetField(field, _hullModel);
                FindButton("ChangeModel").onClick.Invoke();
                workspace.RenderProject(project, assets);
            }
            var form = view.GetComponentInChildren<ContentEditorFormView>();
            form.GetComponentInChildren<CollectionEditorView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "Add level")
                .onClick.Invoke();
            var sprites = form.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field?.MemberName == "SpritePaths")
                .Field;
            var preview = form.GetComponentInChildren<ContentEditorShipModelPreview>(true)
                .GetComponent<RawImage>();
            var area = form.GetComponent<ScrollAreaLayout>().ScrollArea;
            if (!firstSprite)
            {
                project.SetFieldValues(sprites, new[] { image });
                workspace.RenderProject(project, assets);
                yield return WaitForPreview<Texture2D>();
            }
            else if (withModel)
                yield return WaitForPreview<RenderTexture>();
            Canvas.ForceUpdateCanvases();
            area.VerticalNormalizedPosition = 0;
            float offset = area.ContentRoot.anchoredPosition.y;
            float rowPosition = SpriteRowPosition();
            Assert.That(offset, Is.Positive);
            string source = TestContent.Pack.FileResolver.ResolveFile(
                image,
                sprites.MediaExtensions
            );
            string address = ContentPackEditorStorage.ImportAsset(project, source, sprites);
            project.SetFieldValues(sprites, sprites.Values.Append(address));

            using var updatedAssets = ContentPackEditorStorage.CreateAssets(project);
            workspace.RenderProject(project, updatedAssets);
            form.Refresh(rebind: false);
            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(1));
            yield return WaitForPreview<Texture2D>();

            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(1));
            Assert.That(SpriteRowPosition(), Is.EqualTo(rowPosition).Within(1));

            float SpriteRowPosition() =>
                form.GetComponentsInChildren<ContentEditorFieldView>()
                    .Single(row => row.Field?.MemberName == "SpritePaths")
                    .transform.position.y;

            IEnumerator WaitForPreview<T>()
                where T : Texture
            {
                float deadline = Time.realtimeSinceStartup + 8f;
                while (preview.texture is not T && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(preview.texture, Is.InstanceOf<T>());
                yield return null;
            }
        }

        /// <summary>
        /// Provides input focus for the lifetime of this editor when the scene has no event system.
        /// </summary>
        private void EnsureEventSystem()
        {
            if (EventSystem.current == null)
                new GameObject("Editor events", typeof(EventSystem)).transform.SetParent(
                    view.transform
                );
        }

        /// <summary>
        /// Selects an event and lays out its canvas for the PlayMode checks.
        /// </summary>
        /// <returns>The displayed graph viewport.</returns>
        private RectTransform OpenEventCanvas()
        {
            ContentPackEditorRecord gameEvent = project
                .GetCatalogs()
                .First(catalog => catalog.CanAddEvent)
                .Records.First();
            SelectRecord(gameEvent);
            Canvas.ForceUpdateCanvases();
            return (RectTransform)
                view.GetComponentInChildren<ContentEventCanvasViewport>().transform;
        }

        /// <summary>
        /// Runs the same Fit command as the canvas button.
        /// </summary>
        /// <param name="viewport">The active canvas surface.</param>
        private static void FitCanvas(RectTransform viewport) =>
            viewport
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "CanvasFit")
                .onClick.Invoke();

        /// <summary>
        /// Measures the visible card frame in the canvas's local coordinates.
        /// </summary>
        /// <param name="card">The displayed card.</param>
        /// <param name="viewport">The clipping canvas surface.</param>
        /// <returns>The displayed card rectangle.</returns>
        private static Rect CardRectInViewport(ContentEventCard card, RectTransform viewport)
        {
            var rect = (RectTransform)card.transform;
            Vector2 lower = viewport.InverseTransformPoint(rect.TransformPoint(rect.rect.min));
            Vector2 upper = viewport.InverseTransformPoint(rect.TransformPoint(rect.rect.max));
            return Rect.MinMaxRect(lower.x, lower.y, upper.x, upper.y);
        }

        /// <summary>
        /// Moves a card through the same pointer handlers as a canvas drag.
        /// </summary>
        /// <param name="card">The displayed card to move.</param>
        /// <param name="offset">The drag distance in graph coordinates.</param>
        private static void DragCanvasCard(ContentEventCard card, Vector2 offset)
        {
            Transform rect = card.transform;
            var pointer = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, rect.position),
            };
            card.OnPointerDown(pointer);
            card.OnBeginDrag(pointer);
            pointer.position += (Vector2)rect.parent.TransformVector(offset);
            card.OnDrag(pointer);
            card.OnEndDrag(pointer);
        }

        /// <summary>
        /// Opens a ship with the workspace's model camera attached.
        /// </summary>
        /// <param name="billboardOnly">Whether the fixture starts with a tactical billboard.</param>
        private void OpenModelTab(bool billboardOnly = false)
        {
            RequireGraphics();
            ContentPackEditorRecord Ship() =>
                project.GetCatalogs().SelectMany(c => c.Records).Single(r => r.ID == "CSAL001");
            if (billboardOnly)
            {
                var roster = Ship().Catalog.Document;
                var document = XDocument.Parse(roster.Text);
                var ship = document
                    .Root.Elements("CapitalShip")
                    .Single(r => (string)r.Element("TypeID") == "CSAL001");
                ship.Add(
                    new XElement(
                        "Model",
                        new XElement("BillboardImagePath", ship.Element("DisplayImagePath").Value)
                    )
                );
                project.SetDocumentText(roster, document.ToString());
                workspace.RenderProject(project, assets);
            }
            SelectRecord(Ship());
            FindButton("ModelTab").onClick.Invoke();
        }

        /// <summary>
        /// Gets the visible button for the given action.
        /// </summary>
        /// <param name="name">The action name.</param>
        /// <returns>The active button.</returns>
        private Button FindButton(string name) =>
            view.GetComponentsInChildren<Button>().Single(button => button.name == name);

        /// <summary>
        /// Rebuilds the inspector and waits for the ship's model to load.
        /// </summary>
        /// <returns>The frames needed to prepare the preview.</returns>
        private IEnumerator ReloadHullPreview()
        {
            workspace.RenderProject(project, assets);
            var preview = view.GetComponentInChildren<ContentEditorShipModelPreview>(true)
                .GetComponent<RawImage>();
            float deadline = Time.realtimeSinceStartup + 8f;
            while (preview.texture == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(preview.texture, Is.Not.Null);
        }

        /// <summary>
        /// Skips pixel capture checks when Unity is running without a graphics device.
        /// </summary>
        private static void RequireGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Sidebar thumbnail capture requires a graphics device.");
        }

        /// <summary>
        /// Locates the workspace's content search input.
        /// </summary>
        /// <returns>The sidebar search control.</returns>
        private TMP_InputField GetSidebarSearch() =>
            view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search");

        /// <summary>
        /// Retrieves the texture painted for a visible interface row.
        /// </summary>
        /// <param name="caption">The displayed interface name.</param>
        /// <param name="pageKey">The page to check when several branches share a caption.</param>
        /// <returns>The captured texture, once the row has rendered.</returns>
        private Texture GetThumbnail(string caption, string pageKey = null) =>
            view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Single(row =>
                    row.Node?.Caption == caption && (pageKey == null || row.Node.Key == pageKey)
                )
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "Thumbnail")
                .texture;

        /// <summary>
        /// Confirms the offscreen render contains opaque artwork.
        /// </summary>
        /// <param name="texture">The displayed sidebar thumbnail.</param>
        /// <returns>Whether the capture contains a visibly drawn pixel.</returns>
        private static bool HasVisiblePixels(Texture texture)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(texture.width, texture.height);
            Texture2D copy = new(texture.width, texture.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, copy.width, copy.height), 0, 0);
                return copy.GetPixels32()
                    .Any(pixel => pixel.a > 0 && (pixel.r > 0 || pixel.g > 0 || pixel.b > 0));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(copy);
            }
        }
    }
}
