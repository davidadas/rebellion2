using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorAudioViewTests : ContentEditorAudioViewTestBase
    {
        [Test]
        public void Render_StrategyScreen_OffersOnlyTheApplicableAudioTabs()
        {
            SelectPage(AudioPage());
            var tabs = view.GetComponentsInChildren<Button>()
                .Where(button => button.transform.parent.name == "InspectorTabs")
                .Select(button => button.GetComponentInChildren<TMP_Text>().text);
            CollectionAssert.AreEqual(new[] { "Music", "Sound effects", "Voice lines" }, tabs);
            Assert.IsFalse(
                view.GetComponentsInChildren<Button>()
                    .Any(button => button.name is "Duplicate" or "Delete")
            );
            var clips = Rows();
            Assert.That(clips.All(row => row.Clip.Group == "Background music"));
            Assert.That(clips, Is.Not.Empty);
            Assert.That(clips.All(row => row.Clip.FilePath != null && !row.Clip.Local));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_AudioNavigation_ListsScreensOnceAcrossAllThemes()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), true);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Main menu",
                    "Loading screen",
                    "Strategy screen",
                    "Tactical screen",
                    "Officer voices",
                    "Weapons",
                    "Messages",
                    "Events",
                },
                navigation.Find("audio").Children.Select(page => page.Caption)
            );
        }

        [Test]
        public void Render_MainMenuSoundEffects_OffersEachActiveRecording()
        {
            SelectPage(AudioPage("main-menu"));
            ShowTab("Sound effects");

            CollectionAssert.AreEquivalent(
                new[]
                {
                    ApplicationSounds.Select,
                    ApplicationSounds.FactionSelect,
                    ApplicationSounds.GalaxySizeSelect,
                    ApplicationSounds.MultiplayerSelect,
                    ApplicationSounds.HyperspaceJump,
                },
                Library.Fields.Select(item => item.Value)
            );
        }

        [Test]
        public void Render_LoadingScreen_WarnsThatTheReactorFileIsShared()
        {
            SelectPage(AudioPage("loading"));

            var clip = Rows().Single().Clip;
            Assert.That(clip.Address, Is.EqualTo(ApplicationSounds.ShuttleReactor));
            Assert.That(clip.FileDetails, Does.Contain("Fighter selection"));
        }

        [Test]
        public void Render_Weapons_ListsSharedFiringRecordingsOnce()
        {
            SelectPage(AudioPage("weapons"));
            ChooseGroup("Firing");
            var clips = Rows().Select(row => row.Clip).ToArray();

            Assert.That(clips.Any(clip => clip.SharedUses > 1), Is.True);
            Assert.That(clips.Select(clip => clip.Address), Is.Unique);
            Assert.That(clips.All(clip => clip.IsNamedFile && !clip.CanRemove && !clip.CanAppend));
        }

        [Test]
        public void Render_WeaponRecordingsWithoutFieldHelp_HidesEmptyInfoIcons()
        {
            SelectPage(AudioPage("weapons"));
            ChooseGroup("Firing");

            Assert.That(Rows(), Is.Not.Empty);
            Assert.That(
                Rows().Any(row => row.transform.Find("Cue/Info").gameObject.activeSelf),
                Is.False
            );
        }

        [Test]
        public void Render_WeaponSearchByShip_FindsItsSharedFiringSounds()
        {
            SelectPage(AudioPage("weapons"));
            ChooseGroup("Firing");
            Library.GetComponentInChildren<TMP_InputField>().text = "Alliance Dreadnaught";

            Assert.That(Rows(), Is.Not.Empty);
        }

        [Test]
        public void Render_MessageSearch_OmitsOtherCuesUsingTheSameFile()
        {
            SelectPage(AudioPage("messages"));
            Library.GetComponentInChildren<TMP_InputField>().text = "Mine Deployed";

            Assert.That(Rows().Single().Clip.Cue, Is.EqualTo("Mine Deployed"));
        }

        [Test]
        public void Render_EventMessagesWithMatchingFileNames_IdentifiesEachRecipient()
        {
            SelectPage(AudioPage("events"));
            ShowTab("Sound effects");
            ChooseGroup("Han Bounty Hunters");

            CollectionAssert.AreEquivalent(
                new[] { "Message background · Alliance", "Message background · Empire" },
                Rows()
                    .Where(row => row.Clip.FileName == "message-faction-report.wav")
                    .Select(row => row.Clip.Cue)
            );
        }

        [Test]
        public void Render_Messages_ShowsTheBattleReportUseOfTheSameRecording()
        {
            SelectPage(AudioPage("messages"));
            var clip = new ContentEditorAudioCatalog(project)
                .GetClips(Library.Fields)
                .First(item => item.Address == ApplicationSounds.OrbitalBombardment);

            Assert.That(clip.FileDetails, Does.Contain("Battle reports"));
        }

        [Test]
        public void Render_TacticalScreen_SeparatesEffectsFromVoiceLines()
        {
            SelectPage(AudioPage("tactical"));
            var tabs = view.GetComponentsInChildren<Button>()
                .Where(button => button.transform.parent.name == "InspectorTabs")
                .Select(button => button.GetComponentInChildren<TMP_Text>().text);
            CollectionAssert.AreEqual(new[] { "Sound effects", "Voice lines" }, tabs);
            ChooseGroup("Small explosion");
            Assert.That(Rows().Select(row => row.Clip.Group), Is.All.EqualTo("Small explosion"));
        }

        [TestCase("Sound effects")]
        [TestCase("Voice lines")]
        public void Render_ClientOnlyCombatAudio_OnlyOffersFileReplacements(string tab)
        {
            SelectPage(AudioPage("tactical"));
            ShowTab(tab);

            Assert.That(Rows(), Is.Not.Empty);
            Assert.That(
                Rows().All(row => row.Clip.IsNamedFile && row.Clip.Address != null),
                Is.True
            );
            Assert.That(
                view.GetComponentsInChildren<ContentEditorAudioRowView>()
                    .Any(row =>
                        row.transform.Find("Add").gameObject.activeInHierarchy
                        || row.transform.Find("Remove").gameObject.activeInHierarchy
                    ),
                Is.False
            );
        }

        [Test]
        public void Render_SwitchingTheme_ShowsOnlyThatFactionsTracks()
        {
            SelectPage(AudioPage());
            TMP_Dropdown scope = Library
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope");
            Assert.That(scope.options[scope.value].text, Is.EqualTo("Default"));
            Assert.That(scope.options.Count, Is.EqualTo(3));
            ContentPackEditorRecord previous = Rows().First().Clip.Field.Record;
            scope.value = 1;
            var chosen = Rows().First().Clip.Field.Record;
            Assert.That(chosen, Is.Not.SameAs(previous));
            Assert.That(Rows().Select(row => row.Clip.Field.Record), Is.All.SameAs(chosen));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_ChangingFactions_PreservesTheSelectedEffectAndSearch()
        {
            OpenGameplayMod();
            SelectPage(AudioPage("tactical"));
            ChooseGroup("Small explosion");
            var search = Library.GetComponentInChildren<TMP_InputField>();
            search.text = "Small explosion 2";
            var previous = Rows().Single().Clip.Field.Record;

            Library
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope")
                .value = 1;

            var clip = Rows().Single().Clip;
            Assert.That(clip.Field.Record, Is.Not.SameAs(previous));
            Assert.That(clip.Group, Is.EqualTo("Small explosion"));
            Assert.That(clip.Index, Is.EqualTo(1));
            Assert.That(clip.UsesDefault, Is.True);
        }

        [Test]
        public void Render_RemovingAnInlineWeaponSound_KeepsTheInspectorPosition()
        {
            OpenGameplayMod();
            var ship = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "CapitalShip" && record.GetShipHardpoints().Any());
            SelectRecord(ship);
            ShowTab(ContentEditorContentSections.ComponentsSection);
            string path = Path.Combine(folder, "test.wav");
            File.WriteAllText(path, "sample");
            ContentEditorAudioEdits.Import(project, Rows().First().Clip, path, true);
            view.RefreshInspector();
            var row = Rows().First(item => item.Clip.CanRemove);
            var field = row.Clip.Field;
            int count = field.Values.Count;
            var area = row.GetComponentInParent<ScrollAreaView>();
            float top = -((RectTransform)row.transform).anchoredPosition.y;
            area.AlignContentTop(top - 24);
            float before = area.ContentRoot.anchoredPosition.y;
            Assert.That(before, Is.GreaterThan(0));

            row.transform.Find("Remove").GetComponent<Button>().onClick.Invoke();

            Assert.That(field.Values.Count, Is.EqualTo(count - 1));
            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(before).Within(1));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void Render_RemovingADefaultEffect_KeepsItOutOfTheNextFactionOverride(int faction)
        {
            OpenGameplayMod();
            SelectPage(AudioPage("tactical"));
            ChooseGroup("Small explosion");
            var row = Rows().Single(item => item.Clip.Index == 1);
            var expected = row.Clip.Field.Values.Where((_, index) => index != 1).ToArray();
            row.transform.Find("Remove").GetComponent<Button>().onClick.Invoke();

            Library
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "InterfaceScope")
                .value = faction;
            var inherited = Rows().First().Clip;
            string added = Path.Combine(folder, "new-explosion.wav");
            File.WriteAllText(added, "sample");
            ContentEditorAudioEdits.Import(project, inherited, added, true);
            ContentPackEditorStorage.Save(project);

            using var reopened = ContentPackEditorStorage.OpenFolder(
                TestContent.Pack.ContentRootPath,
                project.ProjectRootPath
            );
            var saved = reopened
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Key == inherited.Field.Record.Key)
                .GetFields()
                .Single(field =>
                    field.IsTacticalCue
                    && ContentEditorAudioFiles.CueName(field.Container) == "SmallExplosion"
                );
            CollectionAssert.AreEqual(
                expected.Select(Path.GetFileName).Append(Path.GetFileName(added)),
                saved.Values.Select(Path.GetFileName)
            );
        }

        [Test]
        public void Render_FilteredExplosion_OffersOneAddActionOnTheGroup()
        {
            OpenGameplayMod();
            SelectPage(AudioPage("tactical"));
            ChooseGroup("Small explosion");
            Library.GetComponentInChildren<TMP_InputField>().text = "Small explosion 2";

            var row = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Single(item => item.transform.Find("Add").gameObject.activeInHierarchy);

            Assert.IsTrue(row.IsHeading);
            Assert.That(row.Clip.Group, Is.EqualTo("Small explosion"));
        }

        [Test]
        public void ShowEditedAudioClip_ReplacingAVisibleTrack_KeepsInspectorScrollPosition()
        {
            SelectPage(AudioPage());
            var tracks = Tracks();
            project.SetFieldValues(tracks, Enumerable.Repeat(tracks.Values[0], 40));
            workspace.RenderProject(project, assets);
            var area = Library.GetComponentInParent<ScrollAreaLayout>().ScrollArea;
            area.VerticalNormalizedPosition = 0.5f;
            float offset = area.ContentRoot.anchoredPosition.y;
            Assert.That(offset, Is.Positive);
            var visible = TracksInView();
            var clip = visible[visible.Length / 2];
            string replacement = Path.Combine(folder, "replacement.wav");
            File.WriteAllText(replacement, "replacement");
            ContentEditorAudioEdits.Import(project, clip, replacement, false);

            workspace.RenderProject(project, assets);
            view.ShowEditedAudioClip(clip, false);

            Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(offset).Within(1));
        }

        [Test]
        public void ShowEditedAudioClip_AppendingAFilteredEffect_FocusesTheNewSlot()
        {
            OpenGameplayMod();
            SelectPage(AudioPage("tactical"));
            ChooseGroup("Small explosion");
            var first = Rows().First().Clip;
            var search = Library.GetComponentInChildren<TMP_InputField>();
            search.text = first.Cue;
            int slot = first.Field.Values.Count;
            string added = Path.Combine(folder, "new-explosion.wav");
            File.WriteAllText(added, "sample");
            ContentEditorAudioEdits.Import(project, first, added, true);
            workspace.RenderProject(project, assets);

            view.ShowEditedAudioClip(first, true);

            Assert.That(
                Rows().Single(row => row.Clip.Index == slot).Clip.FileName,
                Is.EqualTo("new-explosion.wav")
            );
            Assert.That(Rows().Select(row => row.Clip.Group), Is.All.EqualTo("Small explosion"));
        }

        [Test]
        public void Render_SharedNotificationRecording_PreservesDistinctTriggers()
        {
            SelectPage(AudioPage());
            ShowTab("Voice lines");
            ChooseGroup("Droid notifications");
            var clips = new ContentEditorAudioCatalog(project).GetClips(Library.Fields);
            var shared = clips
                .Where(clip => clip.Group == "Droid notifications")
                .GroupBy(clip => clip.FilePath)
                .First(group => group.Key != null && group.Count() > 1);

            Library.GetComponentInChildren<TMP_InputField>().text = shared.First().FileName;

            Assert.That(Rows().Select(row => row.Clip.Cue).Distinct().Count(), Is.GreaterThan(1));
            Assert.That(Rows().All(row => row.Clip.SharedUses >= shared.Count()), Is.True);
        }

        [Test]
        public void Render_VoiceSearch_ShowsOneEffectiveRecordingAfterAFileOverride()
        {
            SelectPage(AudioPage());
            ShowTab("Voice lines");
            var search = view.GetComponentInChildren<ContentEditorAudioView>()
                .GetComponentInChildren<TMP_InputField>();
            search.text = "Introduction.wav";
            var original = Rows().Single().Clip;
            Assert.That(original.Group, Is.EqualTo("Campaign briefing"));
            Assert.IsFalse(original.Local);
            Assert.IsFalse(project.IsDirty);
            string replacement = Path.Combine(folder, "local.wav");
            File.WriteAllText(replacement, "replacement");
            ContentEditorAudioEdits.Import(project, original, replacement, false);
            workspace.RenderProject(project, assets);

            Assert.That(search.text, Is.EqualTo("Introduction.wav"));
            var row = Rows().Single();
            Assert.IsTrue(row.Clip.Local);
            Assert.That(row.Clip.Source, Is.EqualTo("This mod"));
            Assert.That(row.transform.Find("Restore").gameObject.activeInHierarchy, Is.True);
        }

        [Test]
        public void Render_SwitchingTabs_StopsThePreviousTransportAndResetsSearch()
        {
            SelectPage(AudioPage());
            var library = view.GetComponentInChildren<ContentEditorAudioView>();
            var search = library.GetComponentInChildren<TMP_InputField>();
            ChooseGroup("Far ahead on planets");
            search.text = "Track 1";
            var row = Rows().Single();
            view.ShowAudioPreview(row.Clip);
            Assert.That(
                row.transform.Find("Play").GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("■")
            );

            ShowTab("Sound effects");

            Assert.That(search.text, Is.Empty);
            Assert.IsNotEmpty(Rows());
            Assert.That(
                Rows()
                    .All(item =>
                        item.transform.Find("Play").GetComponentInChildren<TMP_Text>().text == "▲"
                    )
            );
            Assert.That(Rows().Any(item => item.Clip.Group == "Planet window"));
        }

        [Test]
        public void Render_AllMusic_PutsAlignedColumnLabelsBelowEachTableTitle()
        {
            SelectPage(AudioPage());
            ChooseGroup("All music");

            Assert.IsNull(Library.transform.Find("ColumnHeaders"));
            var headings = view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Where(row => row.IsHeading)
                .ToArray();
            Assert.That(headings.Length, Is.GreaterThan(1));
            foreach (var heading in headings)
            {
                var strip = (RectTransform)heading.transform.Find("ColumnHeaders");
                var title = (RectTransform)heading.transform.Find("Heading");
                Assert.IsTrue(strip.gameObject.activeInHierarchy);
                Assert.That(
                    UILayout.GetSourceRect(strip).yMin,
                    Is.EqualTo(UILayout.GetSourceRect(title).yMax)
                );
                var first = Rows().FirstOrDefault(row => row.Index == heading.Index + 1);
                if (first == null)
                    continue;
                foreach (string column in new[] { "Cue", "File" })
                {
                    var label = (RectTransform)strip.Find("Sort" + column);
                    var value = (RectTransform)first.transform.Find(column);
                    Assert.That(
                        UILayout.GetSourceRect(label).x,
                        Is.EqualTo(UILayout.GetSourceRect(value).x),
                        column
                    );
                }
            }
        }

        [Test]
        public void Render_ClickingFileHeader_CyclesThroughBothDirectionsAndAuthoredOrder()
        {
            SelectPage(AudioPage());
            var original = TracksInView();
            var sorted = original
                .OrderBy(clip => clip.FileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var header = SortButton("Background music", "File");
            var label = header.GetComponentInChildren<TMP_Text>();
            Assert.That(label.text, Is.EqualTo("File ↕"));
            foreach (char glyph in "↕▲▼")
                Assert.IsTrue(
                    label.font.HasCharacter(glyph, searchFallbacks: true, tryAddCharacter: true),
                    glyph.ToString()
                );

            header.onClick.Invoke();
            CollectionAssert.AreEqual(sorted, TracksInView());
            Assert.That(label.text, Is.EqualTo("File ▲"));
            header.onClick.Invoke();
            CollectionAssert.AreEqual(sorted.Reverse(), TracksInView());
            Assert.That(label.text, Is.EqualTo("File ▼"));
            header.onClick.Invoke();
            CollectionAssert.AreEqual(original, TracksInView());
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void Render_FilterLeavesOneTrack_KeepsItsHeadingReadableUntilSortingResumes()
        {
            view.SetColorMode(ContentEditorColorMode.Light);
            SelectPage(AudioPage());
            var search = Library.GetComponentInChildren<TMP_InputField>();
            var header = SortButton("Background music", "Cue");

            search.text = "Track 2";

            Assert.That(header.IsInteractable(), Is.False);
            Assert.That(
                (Color32)header.targetGraphic.canvasRenderer.GetColor(),
                Is.EqualTo(
                    (Color32)
                        ContentEditorAppearance.ColorFor(
                            ContentEditorColorMode.Light,
                            ContentEditorColorRole.Muted
                        )
                )
            );
            search.text = string.Empty;
            Assert.That(header.IsInteractable(), Is.True);
            Assert.That(
                (Color32)header.targetGraphic.canvasRenderer.GetColor(),
                Is.EqualTo(
                    (Color32)
                        ContentEditorAppearance.ColorFor(
                            ContentEditorColorMode.Light,
                            ContentEditorColorRole.Text
                        )
                )
            );
        }

        [Test]
        public void Render_SortingOneTable_PreservesTheOtherTablesOrderAndTheOriginalEditSlot()
        {
            SelectPage(AudioPage());
            ChooseGroup("All music");
            var original = TracksInView();
            var other = Rows().First(row => row.Clip.Group == "Far ahead on planets").Clip;
            var header = SortButton("Background music", "Cue");
            header.onClick.Invoke();
            header.onClick.Invoke();

            CollectionAssert.AreEqual(original.Reverse(), TracksInView());
            Assert.That(Rows().Single(row => row.Clip.Group == other.Group).Clip, Is.SameAs(other));
            ContentEditorAudioClip requested = null;
            Library.Requested += (clip, action) => requested = clip;
            Rows()
                .Single(row => row.Index == 1)
                .transform.Find("Replace")
                .GetComponent<Button>()
                .onClick.Invoke();
            Assert.That(requested, Is.SameAs(original.Last()));
        }

        [Test]
        public void Render_SortingFromAPinnedHeading_KeepsItsPositionAndOrdersNumberedTracks()
        {
            SelectPage(AudioPage());
            var tracks = Tracks();
            project.SetFieldValues(tracks, Enumerable.Repeat(tracks.Values[0], 40));
            workspace.RenderProject(project, assets);
            var area = Library.GetComponentInParent<ScrollAreaLayout>().ScrollArea;
            area.AlignContentTop(300);
            var header = SortButton("Background music", "Cue");
            Assert.That(header.IsInteractable(), Is.True);
            var previous = EventSystem.current;
            var events = new GameObject("Audio events", typeof(EditModeEventSystem));
            try
            {
                EventSystem.current = events.GetComponent<EventSystem>();
                header.Select();
                Assert.That(
                    EventSystem.current.currentSelectedGameObject,
                    Is.SameAs(header.gameObject)
                );
                header.onClick.Invoke();
                var slots = TracksInView().Select(clip => clip.Index).ToArray();
                CollectionAssert.Contains(slots, 9);
                CollectionAssert.AreEqual(Enumerable.Range(slots[0], slots.Length), slots);
                Assert.That(area.ContentRoot.anchoredPosition.y, Is.EqualTo(300).Within(1));
                Assert.That(SortButton("Background music", "Cue"), Is.SameAs(header));
                Assert.That(
                    UILayout
                        .GetSourceRect(
                            (RectTransform)
                                header.GetComponentInParent<ContentEditorAudioRowView>().transform
                        )
                        .y,
                    Is.EqualTo(300)
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(events);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void Render_SortingByStatus_PreservesEqualSlotsAndTheFilteredOrder()
        {
            SelectPage(AudioPage());
            var field = Tracks();
            project.SetAudioClip(field, 0, field.Values[1]);
            workspace.RenderProject(project, assets);
            var original = TracksInView();
            Assert.That(original.Select(clip => clip.Status).Distinct().Count(), Is.GreaterThan(1));
            SortButton("Background music", "Status").onClick.Invoke();
            var search = Library.GetComponentInChildren<TMP_InputField>();
            search.text = "Track 1";
            search.text = string.Empty;

            CollectionAssert.AreEqual(
                original.OrderBy(clip => clip.Status, StringComparer.OrdinalIgnoreCase),
                TracksInView()
            );
        }

        [Test]
        public void Render_ReusingAnUnassignedSlot_ClearsTheNoClipEmphasis()
        {
            OpenGameplayMod();
            SelectPage(AudioPage("tactical"));
            ChooseGroup("Fighter selection");
            var file = Rows().Single().transform.Find("File").GetComponent<TMP_Text>();
            Assert.That(file.text, Is.EqualTo("No clip"));
            Assert.That(file.fontStyle, Is.EqualTo(FontStyles.Bold));
            Assert.That(
                file.color,
                Is.EqualTo(
                    ContentEditorAppearance.ColorFor(
                        ContentEditorColorMode.Dark,
                        ContentEditorColorRole.Accent
                    )
                )
            );

            ChooseGroup("Small explosion");
            Assert.That(file.text, Is.Not.EqualTo("No clip"));
            Assert.That(file.fontStyle, Is.EqualTo(FontStyles.Normal));
            Assert.That(
                file.color,
                Is.EqualTo(
                    ContentEditorAppearance.ColorFor(
                        ContentEditorColorMode.Dark,
                        ContentEditorColorRole.Muted
                    )
                )
            );
        }

        [Test]
        public void Render_ChangingTheGroupFilter_KeepsTheAuthoredTrackPositions()
        {
            SelectPage(AudioPage());
            ChooseGroup("Far ahead on planets");
            ChooseGroup("Background music");
            var rows = Rows();
            Assert.IsNotEmpty(rows);
            Assert.That(rows.All(item => item.Clip.IsTrack));
            CollectionAssert.AreEqual(
                Enumerable.Range(0, rows[0].Clip.Field.Values.Count),
                rows.Select(row => row.Clip.Index)
            );
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Render_NumberedVoiceSearch_FindsOnlyTheDisplayedOption()
        {
            SelectPage(AudioPage());
            ShowTab("Voice lines");
            var search = view.GetComponentInChildren<ContentEditorAudioView>()
                .GetComponentInChildren<TMP_InputField>();

            search.text = "Invalid order rejected 2";

            var row = Rows().Single();
            Assert.That(row.Clip.Index, Is.EqualTo(1));
            Assert.That(
                row.transform.Find("Cue").GetComponent<TMP_Text>().text,
                Is.EqualTo(search.text)
            );
        }

        [Test]
        public void Render_FilteredVoiceVariant_OffersAddOnTheVisibleCue()
        {
            SelectPage(AudioPage());
            ShowTab("Voice lines");
            Library.GetComponentInChildren<TMP_InputField>().text = "Invalid order rejected 2";

            var row = Rows().Single();

            Assert.That(row.transform.Find("Add").gameObject.activeInHierarchy, Is.True);
        }

        [Test]
        public void Render_FilteredAppendedVoiceVariant_ResetsItsEntireList()
        {
            OpenGameplayMod();
            SelectPage(AudioPage("tactical"));
            ShowTab("Voice lines");
            var search = Library.GetComponentInChildren<TMP_InputField>();
            search.text = "Fleet ready";
            var field = Rows().First().Clip.Field;
            var inherited = field.Values.ToArray();
            project.SetAudioClip(field, inherited.Length, inherited[0]);
            workspace.RenderProject(project, assets);
            search.text = $"Fleet ready {inherited.Length + 1}";

            var restore = Rows().Single().transform.Find("Restore").GetComponent<Button>();
            Assert.That(restore.gameObject.activeInHierarchy, Is.True);
            restore.onClick.Invoke();
            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Reset list")
                .onClick.Invoke();

            search.text = "Fleet ready";
            CollectionAssert.AreEqual(inherited, Rows().First().Clip.Field.Values);
        }

        [Test]
        public void Render_FilteredVoiceOverrideWithAppendedLine_OffersBothRestoreTargets()
        {
            OpenGameplayMod();
            SelectPage(AudioPage());
            ShowTab("Voice lines");
            Library.GetComponentInChildren<TMP_InputField>().text = "Invalid order rejected 2";
            var clip = Rows().Single().Clip;
            string replacement = Path.Combine(folder, "replacement.wav");
            File.WriteAllText(replacement, "replacement");
            ContentEditorAudioEdits.Import(project, clip, replacement, false);
            project.SetAudioClip(clip.Field, clip.Field.Values.Count, clip.Field.Values[0]);
            workspace.RenderProject(project, assets);

            Rows().Single().transform.Find("Restore").GetComponent<Button>().onClick.Invoke();

            var actions = view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Select(button => button.GetComponentInChildren<TMP_Text>().text);
            CollectionAssert.IsSubsetOf(new[] { "Restore file", "Reset list" }, actions);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Render_SharedResultRecording_RestoresOnlyAfterConfirmation(bool confirm)
        {
            var row = ShowOverriddenResult();
            var catalog = new ContentEditorAudioCatalog(project);
            int uses = catalog
                .GetClips(AudioPage().Fields)
                .Count(clip => clip.FilePath == row.Clip.FilePath);
            Assert.That(uses, Is.GreaterThan(1));
            int requests = 0;
            view.AudioActionRequested += (_, action) =>
            {
                if (action == ContentEditorAudioAction.Restore)
                    requests++;
            };

            row.transform.Find("Restore").GetComponent<Button>().onClick.Invoke();

            Assert.That(requests, Is.Zero);
            var dialog = view.GetComponentInChildren<ActionDialogView>();
            Assert.That(
                dialog
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.Contains($"{uses} assignments")),
                Is.True
            );
            if (confirm)
                dialog
                    .GetComponentsInChildren<Button>()
                    .Single(button =>
                        button.GetComponentInChildren<TMP_Text>().text == "Restore file"
                    )
                    .onClick.Invoke();
            else
                dialog.TryCancel();
            Assert.That(requests, Is.EqualTo(confirm ? 1 : 0));
        }

        [Test]
        public void Render_SharedResultRecording_FitsTheRestoreCaption()
        {
            var row = ShowOverriddenResult();
            Canvas.ForceUpdateCanvases();
            var label = row.transform.Find("Restore").GetComponentInChildren<TMP_Text>();

            Assert.That(label.preferredWidth, Is.LessThanOrEqualTo(label.rectTransform.rect.width));
        }

        [Test]
        public void Render_SharedResultRecording_ReplacementStillTargetsOneAssignment()
        {
            var row = ShowOverriddenResult();

            Assert.That(
                row.transform.Find("Replace").GetComponentInChildren<TMP_Text>().text,
                Is.EqualTo("Replace…")
            );
        }

        [Test]
        public void Render_ChangedResultAssignment_RestoresWithoutAFilePrompt()
        {
            var row = ShowOverriddenResult();
            string replacement = Path.Combine(folder, "alternate.wav");
            File.WriteAllText(replacement, "alternate");
            ContentEditorAudioEdits.Import(project, row.Clip, replacement, false);
            workspace.RenderProject(project, assets);
            ContentEditorAudioClip requested = null;
            view.AudioActionRequested += (clip, action) => requested = clip;

            Rows().Single().transform.Find("Restore").GetComponent<Button>().onClick.Invoke();

            Assert.That(requested, Is.SameAs(Rows().Single().Clip));
        }

        [Test]
        public void Render_FilterHidesPlayingClip_CancelsThePreview()
        {
            SelectPage(AudioPage());
            var search = view.GetComponentInChildren<ContentEditorAudioView>()
                .GetComponentInChildren<TMP_InputField>();
            ChooseGroup("Far ahead on planets");
            var clip = Rows().Single().Clip;
            view.ShowAudioPreview(clip);
            int stopped = 0;
            view.PreviewCancelled += () => stopped++;

            search.text = "Far ahead";
            Assert.That(stopped, Is.Zero);
            search.text = "Behind";
            Assert.That(stopped, Is.EqualTo(1));
        }

        [TestCase(ApplicationSounds.Select)]
        [TestCase(ApplicationSounds.ShuttleReactor)]
        [TestCase(ApplicationSounds.ChatReceived)]
        public void RenderValidationIssue_InvalidScreenRecording_RevealsTheReportedRow(
            string address
        )
        {
            string target = Path.Combine(project.ProjectRootPath, "Content", address + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, "invalid");
            using ContentPackEditorProject snapshot = ContentPackEditorStorage.OpenFolder(
                project.ContentRootPath,
                project.ProjectRootPath,
                project.Definition
            );
            ContentPackEditorField field = snapshot
                .GetMediaReferences(snapshot.CreateResolver(), ContentPackEditorMediaType.Audio)
                .First(item => item.Address == address && item.Field.IsRecording)
                .Field;

            view.RenderValidationIssue(
                new ContentEditorValidationIssue(
                    new InvalidDataException("Invalid recording."),
                    field,
                    "Check this recording."
                )
            );
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();

            Assert.That(Rows().Select(row => row.Clip.Address), Does.Contain(address));
        }

        [Test]
        public void RenderValidationIssue_SecondAdvisorVariant_HighlightsTheReportedRecording()
        {
            var field = AudioPage()
                .Fields.Last(item => item.MemberName == "AudioOptions" && item.Values.Count > 1);
            string address = field.GetMediaAddress(field.Values[1]);
            view.RenderValidationIssue(
                new ContentEditorValidationIssue(
                    new InvalidDataException("Invalid recording."),
                    field,
                    "Check this recording.",
                    address
                )
            );

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();

            var error = ContentEditorAppearance.ColorFor(
                ContentEditorColorMode.Dark,
                ContentEditorColorRole.Error
            );
            var highlighted = Rows()
                .Single(row => row.transform.Find("Cue").GetComponent<TMP_Text>().color == error);
            Assert.That(highlighted.Clip.Address, Is.EqualTo(address));
        }

        [Test]
        public void Reveal_DirectoryFileUsedByExplicitCue_HighlightsTheNamedRow()
        {
            using var sample = ContentEditorTestData.CreateLoadableProject(
                Path.Combine(folder, "Content")
            );
            var theme = sample.Documents.Single(document =>
                document.Address.EndsWith("Factions/Alliance/Strategy/UI/theme.xml")
            );
            var xml = XElement.Parse(theme.Text);
            xml.Descendants("StrategyAdvisor")
                .Single()
                .Add(
                    new XElement("AudioRoot", "Application/Audio"),
                    new XElement(
                        "InvalidOrderRejected",
                        new XElement("AudioPath", "Application/Audio/tone")
                    )
                );
            sample.SetDocumentText(theme, xml.ToString());
            workspace.RenderProject(sample, assets);
            var root = sample
                .GetCatalogs()
                .Single(catalog => catalog.Document == theme)
                .Records.SelectMany(record => record.GetFields())
                .Single(field => field.MemberName == "AudioRoot");

            view.ShowField(root, "Check this recording.", "Application/Audio/tone.wav");

            var error = ContentEditorAppearance.ColorFor(
                ContentEditorColorMode.Dark,
                ContentEditorColorRole.Error
            );
            var highlighted = Rows()
                .Single(row => row.transform.Find("Cue").GetComponent<TMP_Text>().color == error);
            Assert.That(highlighted.Clip.Field.MemberName, Is.EqualTo("AudioPath"));
        }

        [Test]
        public void Reveal_FilteredVoiceField_ShowsTheReportedRecording()
        {
            var page = AudioPage();
            SelectPage(page);
            ShowTab("Voice lines");
            var library = view.GetComponentInChildren<ContentEditorAudioView>();
            var field = page.Fields.Last(item =>
                item.MemberName == "AudioOptions" && item.Values.Count > 1
            );
            library.GetComponentInChildren<TMP_InputField>().text = "No matching recording";
            Assert.That(Rows(), Is.Empty);

            view.ShowField(field, "Check this recording.");

            var target = Rows().First(row => row.Clip.Field.XmlElement == field.XmlElement);
            Assert.That(
                target.transform.Find("Cue").GetComponent<TMP_Text>().color,
                Is.EqualTo(
                    ContentEditorAppearance.ColorFor(
                        ContentEditorColorMode.Dark,
                        ContentEditorColorRole.Error
                    )
                )
            );
            Assert.IsFalse(project.IsDirty);
        }

        [TestCase(260)]
        [TestCase(340)]
        [TestCase(420)]
        [TestCase(680)]
        [TestCase(900)]
        [TestCase(1200)]
        [TestCase(1850)]
        public void Render_OverriddenVoiceOptions_KeepTheStatusAndActionsSeparate(int width)
        {
            var page = AudioPage();
            SelectPage(page);
            var library = view.GetComponentInChildren<ContentEditorAudioView>();
            var field = page.Fields.First(item =>
                item.MemberName == "AudioOptions" && item.Values.Count > 1
            );
            var original = new ContentEditorAudioCatalog(project).GetFieldClips(field).First();
            string replacement = Path.Combine(folder, "local.wav");
            File.WriteAllText(replacement, "replacement");
            ContentEditorAudioEdits.Import(project, original, replacement, false);
            ((RectTransform)library.transform.parent).SetSizeWithCurrentAnchors(
                RectTransform.Axis.Horizontal,
                width
            );

            library.Render(project, page.Key, new[] { field }, true);
            var row = Rows().Single(item => item.Clip.Index == 0);
            Assert.That(
                Rows()
                    .Select(item =>
                        UILayout.GetSourceRect((RectTransform)item.transform.Find("Replace")).x
                    )
                    .Distinct()
                    .Count(),
                Is.EqualTo(1)
            );
            var controls = new[]
            {
                "Play",
                "Cue",
                "File",
                "Status",
                "Replace",
                "Add",
                "Restore",
                "Remove",
            }
                .Select(name => (RectTransform)row.transform.Find(name))
                .ToArray();
            Assert.That(controls.All(rect => rect.gameObject.activeInHierarchy), Is.True);
            var bounds = UILayout.GetSourceRect((RectTransform)row.transform);
            foreach (var control in controls)
            {
                RectInt rect = UILayout.GetSourceRect(control);
                Assert.That(rect.width, Is.GreaterThan(1), control.name);
                Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(0), control.name);
                Assert.That(rect.xMax, Is.LessThanOrEqualTo(bounds.width), control.name);
                Assert.That(rect.yMax, Is.LessThanOrEqualTo(bounds.height), control.name);
                foreach (var other in controls.Where(item => item != control))
                    Assert.IsFalse(
                        rect.Overlaps(UILayout.GetSourceRect(other)),
                        control.name + " and " + other.name
                    );
            }
        }

        [TestCase("task force 4")]
        [TestCase("task force4")]
        [TestCase("task-force-4")]
        public void Render_NumberedTacticalSearch_FindsTheSameCue(string term)
        {
            SelectPage(AudioPage("tactical"));
            ShowTab("Voice lines");

            Library.GetComponentInChildren<TMP_InputField>().text = term;

            Assert.That(
                Rows().Select(row => row.Clip.Cue),
                Does.Contain("Task force 4 beginning maneuver")
            );
        }

        [TestCase("Projects")]
        [TestCase("Browse")]
        [TestCase("Library")]
        public void SetWorkspaceNavigation_LeavingTheEditor_CancelsThePreview(string destination)
        {
            SelectPage(AudioPage());
            view.ShowAudioPreview(Rows().First().Clip);
            int cancellations = 0;
            view.PreviewCancelled += () => cancellations++;

            if (destination == "Projects")
                view.ShowProjects();
            else
                view.SetWorkspaceNavigation(Enum.Parse<ContentEditorPage>(destination));

            Assert.That(cancellations, Is.EqualTo(1));
        }

        [Test]
        public void Reveal_ScrollingAwayAndResizing_KeepsTheReportedCueMarked()
        {
            ContentEditorTreeNode page = AudioPage();
            SelectPage(page);
            ShowTab("Voice lines");
            ContentPackEditorField field = page.Fields.Last(item =>
                item.MemberName == "AudioOptions" && item.Values.Count > 1
            );
            view.ShowField(field, "Check this recording.");
            ScrollAreaView area = Library.GetComponentInParent<ScrollAreaLayout>().ScrollArea;
            float offset = area.ContentRoot.anchoredPosition.y;

            area.VerticalNormalizedPosition = 1;
            area.AlignContentTop(offset);
            view.GetComponentInChildren<ContentEditorFormView>().Refresh(false);

            ContentEditorAudioRowView target = Rows()
                .First(row => row.Clip.Field.XmlElement == field.XmlElement);
            Assert.That(
                target.transform.Find("Cue").GetComponent<TMP_Text>().color,
                Is.EqualTo(
                    ContentEditorAppearance.ColorFor(
                        ContentEditorColorMode.Dark,
                        ContentEditorColorRole.Error
                    )
                )
            );
        }

        [Test]
        public void Reveal_SuccessfulValidation_ClearsTheReportedCueOnRefresh()
        {
            SelectPage(AudioPage());
            ContentEditorAudioClip clip = Rows().First().Clip;
            view.ShowField(clip.Field, "Check this recording.");
            view.RenderValidationResult("No errors.", Array.Empty<string>());
            view.GetComponentInChildren<ContentEditorFormView>().Refresh(false);

            ContentEditorAudioRowView row = Rows().First(item => item.Clip.SameSlot(clip));
            Assert.That(
                row.transform.Find("Cue").GetComponent<TMP_Text>().color,
                Is.EqualTo(
                    ContentEditorAppearance.ColorFor(
                        ContentEditorColorMode.Dark,
                        ContentEditorColorRole.Text
                    )
                )
            );
        }

        [Test]
        public void Render_ChangedAssignmentToInheritedRecording_IdentifiesTheFileProvider()
        {
            SelectPage(AudioPage());
            string alternate = Tracks().Values[0];
            ChooseGroup("Far ahead on planets");
            project.SetAudioClip(Rows().Single().Clip.Field, 0, alternate);
            workspace.RenderProject(project, assets);

            Library.GetComponentInChildren<UICheckboxView>().GetComponentInChildren<Toggle>().isOn =
                true;
            ContentEditorAudioRowView changed = Rows().Single();
            Assert.That(changed.Clip.FileDetails, Does.Contain("Inherited recording"));
            Assert.That(
                changed.transform.Find("Status").GetComponent<TMP_Text>().text,
                Is.EqualTo("Changed")
            );
        }

        [TestCase("Far ahead on planets")]
        [TestCase("Track 2")]
        public void Render_FilteredSectionReset_AsksBeforeChangingHiddenAssignments(string term)
        {
            SelectPage(AudioPage());
            ContentPackEditorField tracks = ChangeTrackList();
            string[] edited = tracks.Values.ToArray();
            Library.GetComponentInChildren<TMP_InputField>().text = term;

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ResetSection")
                .onClick.Invoke();

            ActionDialogView dialog = view.GetComponentInChildren<ActionDialogView>();
            Assert.That(
                dialog
                    .GetComponentsInChildren<TMP_Text>()
                    .Any(label => label.text.Contains("1 edited setting")),
                Is.True
            );
            dialog.TryCancel();
            CollectionAssert.AreEqual(edited, tracks.Values);
        }

        [Test]
        public void Render_OnlyUnchangedTracksHidden_ResetsTheVisibleEditWithoutAPrompt()
        {
            SelectPage(AudioPage());
            ContentPackEditorField tracks = Tracks();
            string[] inherited = tracks.Values.ToArray();
            project.SetAudioClip(tracks, 0, inherited[1]);
            workspace.RenderProject(project, assets);
            Library.GetComponentInChildren<TMP_InputField>().text = "Track 1";

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ResetSection")
                .onClick.Invoke();

            CollectionAssert.AreEqual(inherited, Tracks().Values);
        }

        [Test]
        public void Render_ListResetAfterAppending_RestoresOnlyThatListAndSupportsUndo()
        {
            SelectPage(AudioPage());
            string[] inherited = Tracks().Values.ToArray();
            ChooseGroup("Far ahead on planets");
            project.SetAudioClip(Rows().Single().Clip.Field, 0, inherited[0]);
            ChooseGroup("Background music");
            string[] edited = ChangeTrackList().Values.ToArray();
            ContentEditorAudioRowView heading =
                view.GetComponentsInChildren<ContentEditorAudioRowView>()
                    .Single(row => row.IsHeading && row.Clip.IsTrack);

            heading.transform.Find("Restore").GetComponent<Button>().onClick.Invoke();
            view.GetComponentInChildren<ActionDialogView>()
                .GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<TMP_Text>().text == "Reset list")
                .onClick.Invoke();

            CollectionAssert.AreEqual(inherited, Tracks().Values);
            ChooseGroup("Far ahead on planets");
            Assert.That(Rows().Single().Clip.Address, Is.EqualTo(inherited[0]));
            ChooseGroup("Background music");
            Assert.That(project.Undo(), Is.True);
            workspace.RenderProject(project, assets);
            CollectionAssert.AreEqual(edited, Tracks().Values);
        }

        [Test]
        public void Render_KeyboardMoveBetweenGroups_HighlightsTheNextClip()
        {
            SelectPage(AudioPage());
            ChooseGroup("All music");
            EventSystem previous = EventSystem.current;
            GameObject events = new("Audio events", typeof(EditModeEventSystem));
            try
            {
                EventSystem.current = events.GetComponent<EventSystem>();
                ContentEditorAudioRowView firstTrack = Rows()
                    .First(row => row.Clip.Group == "Far ahead on planets");
                ContentEditorAudioRowView prior = Rows()
                    .Single(row => row.Index == firstTrack.Index - 2);
                prior.FocusForNavigation();

                prior.OnMove(
                    new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down }
                );

                Assert.That(
                    EventSystem.current.currentSelectedGameObject,
                    Is.EqualTo(firstTrack.gameObject)
                );
                Assert.That(
                    firstTrack.GetComponent<RawImage>().color,
                    Is.EqualTo(
                        ContentEditorAppearance.ColorFor(
                            ContentEditorColorMode.Dark,
                            ContentEditorColorRole.Selection
                        )
                    )
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(events);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        /// <summary>
        /// Overrides a result recording and filters out the other assignments that use it.
        /// </summary>
        /// <returns>The visible result row.</returns>
        private ContentEditorAudioRowView ShowOverriddenResult()
        {
            SelectPage(AudioPage());
            ChooseGroup("After battle");
            Library.GetComponentInChildren<TMP_InputField>().text = "Defeat";
            var clip = Rows().Single().Clip;
            string path = Path.Combine(
                project.PackRootPath,
                Path.GetRelativePath(TestContent.Pack.FileResolver.PackRootPath, clip.FilePath)
            );
            Assert.That(
                Path.GetFullPath(path),
                Does.StartWith(project.PackRootPath + Path.DirectorySeparatorChar)
            );
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "local");
            workspace.RenderProject(project, assets);
            return Rows().Single();
        }

        /// <summary>
        /// Finds a visible sort control by its table and column.
        /// </summary>
        /// <param name="group">The displayed group name.</param>
        /// <param name="column">The displayed column name.</param>
        /// <returns>The button under this table's title.</returns>
        private Button SortButton(string group, string column) =>
            view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Single(row => row.IsHeading && row.Clip.Group == group)
                .transform.Find("ColumnHeaders/Sort" + column)
                .GetComponent<Button>();

        /// <summary>
        /// Reads the background playlist in displayed order independently of pooling.
        /// </summary>
        /// <returns>The ordered visible recordings.</returns>
        private ContentEditorAudioClip[] TracksInView() =>
            Rows()
                .Where(row => row.Clip.Group == "Background music")
                .OrderBy(row => row.Index)
                .Select(row => row.Clip)
                .ToArray();

        /// <summary>
        /// Gets the current background rotation.
        /// </summary>
        /// <returns>The field owning the visible tracks.</returns>
        private ContentPackEditorField Tracks() => Rows().First(row => row.Clip.IsTrack).Clip.Field;

        /// <summary>
        /// Replaces a track and appends another copy to make individual slot matching ambiguous.
        /// </summary>
        /// <returns>The refreshed assignment list.</returns>
        private ContentPackEditorField ChangeTrackList()
        {
            ContentPackEditorField tracks = Tracks();
            project.SetAudioClip(tracks, 0, tracks.Values[1]);
            project.SetAudioClip(tracks, tracks.Values.Count, tracks.Values[0]);
            workspace.RenderProject(project, assets);
            return Tracks();
        }
    }
}
