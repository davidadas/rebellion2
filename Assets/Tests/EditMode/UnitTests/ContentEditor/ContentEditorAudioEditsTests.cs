using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorAudioEditsTests : ContentPackEditorTestBase
    {
        [Test]
        public void Restore_ChangedMenuMusic_RevealsTheExistingModRecording()
        {
            using var project = CreateAudioProject();
            string path = Path.Combine(
                project.ProjectRootPath,
                "Content",
                "Application",
                "Audio",
                "menu.wav"
            );
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "working copy");
            ContentEditorAudioEdits.Import(
                project,
                MenuMusic(project),
                Recording("alternate.wav"),
                false
            );

            ContentEditorAudioEdits.Restore(project, MenuMusic(project));

            var restored = MenuMusic(project);
            Assert.That(restored.FilePath, Is.EqualTo(path));
            Assert.That(restored.Source, Is.EqualTo("This mod"));
            Assert.That(restored.Local, Is.True);
        }

        [Test]
        public void Import_SecondaryTrackForASingleItemAlias_SavesOnlyTheEditedPlaylist()
        {
            using var project = CreateAudioProject();
            var first = Clips(project)
                .Single(clip => clip.Category == ContentEditorAudioGroup.AheadOnPlanets);

            ContentEditorAudioEdits.Import(project, first, Recording("next.wav"), true);
            ContentPackEditorStorage.Save(project);

            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            var clips = Clips(reopened);
            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/first", "Pack/Assets/next.wav" },
                clips
                    .Where(clip => clip.Category == ContentEditorAudioGroup.AheadOnPlanets)
                    .Select(clip => clip.Address)
            );
            Assert.That(
                clips
                    .Single(clip => clip.Category == ContentEditorAudioGroup.BehindOnPlanets)
                    .Field.MemberName,
                Is.EqualTo(nameof(StrategyMusicTheme.DisadvantageTrackPath))
            );
        }

        [Test]
        public void Restore_ChangedSingleItemAlias_RecoversTheInheritedTrack()
        {
            using var project = CreateAudioProject();
            var clip = Clips(project)
                .Single(item => item.Category == ContentEditorAudioGroup.AheadOnPlanets);
            ContentEditorAudioEdits.Import(project, clip, Recording("replacement.wav"), false);

            ContentEditorAudioEdits.Restore(
                project,
                Clips(project)
                    .Single(item => item.Category == ContentEditorAudioGroup.AheadOnPlanets)
            );

            Assert.That(
                Clips(project)
                    .Single(item => item.Category == ContentEditorAudioGroup.AheadOnPlanets)
                    .Address,
                Is.EqualTo("Pack/Audio/first")
            );
        }

        [Test]
        public void Import_DuplicateTracks_ReplacesOnlyTheChosenSlot()
        {
            using var project = CreateAudioProject();
            var tracks = Tracks(project);
            ContentEditorAudioEdits.Import(project, tracks[1], Recording("new.wav"), false);
            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/first", "Pack/Assets/new.wav" },
                tracks[0].Field.Values
            );
            Assert.IsTrue(project.Undo());
            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/first", "Pack/Audio/first" },
                Tracks(project)[0].Field.Values
            );
            Assert.IsFalse(File.Exists(Path.Combine(project.PackRootPath, "Assets", "new.wav")));
        }

        [Test]
        public void Import_AddedTrack_AppendsEvenWhenTheFilenameMatchesAnInheritedFile()
        {
            WriteFixtureFile("Assets/new.ogg", "old");
            using var project = CreateAudioProject();
            var first = Tracks(project)[0];
            ContentEditorAudioEdits.Import(project, first, Recording("new.wav"), true);
            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/first", "Pack/Audio/first", "Pack/Assets/new-2.wav" },
                first.Field.Values
            );
        }

        [Test]
        public void Restore_ChangedTracks_PreservesTheOtherChanges()
        {
            using var project = CreateAudioProject();
            ContentEditorAudioEdits.Import(
                project,
                Tracks(project)[0],
                Recording("one.wav"),
                false
            );
            ContentEditorAudioEdits.Import(
                project,
                Tracks(project)[1],
                Recording("two.wav"),
                false
            );
            ContentEditorAudioEdits.Restore(project, Tracks(project)[0]);
            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/first", "Pack/Assets/two.wav" },
                Tracks(project)[0].Field.Values
            );
        }

        [Test]
        public void Import_LastSilentVariant_ReplacesThatSlotAndPreservesOtherSilentEntries()
        {
            using var project = CreateAudioProject(clientOnly: false);
            var variants = Clips(project).Where(clip => clip.Field.MemberName == "Paths").ToArray();
            Assert.That(variants.Length, Is.EqualTo(3));
            ContentEditorAudioEdits.Import(project, variants[2], Recording("ready.wav"), false);
            CollectionAssert.AreEqual(
                new[] { "", "Pack/Audio/first", "Pack/Assets/ready.wav" },
                variants[2].Field.Values
            );
        }

        [Test]
        public void Import_ClientOnlyVoiceAppend_KeepsTheScheduledVariants()
        {
            using var project = CreateAudioProject();
            var clip = Clips(project).Single(item => item.Field.IsTacticalCue);

            Assert.Throws<ArgumentException>(() =>
                ContentEditorAudioEdits.Import(project, clip, Recording("extra.wav"), true)
            );

            Assert.That(clip.Index, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "", "Pack/Audio/first", "" }, clip.Field.Values);
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void Import_AdvisorOption_ReplacesTheNamedFileWithoutChangingTheList()
        {
            using var project = CreateAudioProject();
            var option = Clips(project)
                .Single(clip => clip.Field.MemberName == "AudioOptions" && clip.Index == 0);
            ContentEditorAudioEdits.Import(project, option, Recording("option.wav"), false);
            var changed = Clips(project).Single(clip => clip.Local);
            Assert.That(changed.FileName, Is.EqualTo("first.wav"));
            Assert.That(changed.Field.Document.IsDirty, Is.False);
            CollectionAssert.AreEqual(new[] { "first", "second" }, changed.Field.Values);
        }

        [Test]
        public void Restore_NamedRecording_RevealsTheInheritedFileAndSupportsUndo()
        {
            using var project = CreateAudioProject();
            var original = Clips(project).Single(clip => clip.Field.MemberName == "Audio");
            ContentEditorAudioEdits.Import(project, original, Recording("replacement.wav"), false);
            var local = Clips(project).Single(clip => clip.Field.MemberName == "Audio");
            Assert.That(local.Local, Is.True);
            Assert.That(local.FileName, Is.EqualTo("enabled.wav"));
            Assert.That(File.ReadAllText(local.FilePath), Is.EqualTo("replacement.wav"));
            Assert.That(local.Field.Document.IsDirty, Is.False);
            ContentEditorAudioEdits.Restore(project, local);
            Assert.That(File.Exists(local.FilePath), Is.False);
            Assert.That(File.ReadAllText(original.FilePath), Is.EqualTo("base"));
            Assert.That(project.Undo(), Is.True);
            Assert.That(File.ReadAllText(local.FilePath), Is.EqualTo("replacement.wav"));
            Assert.That(project.Redo(), Is.True);
            Assert.That(File.Exists(local.FilePath), Is.False);
        }

        [Test]
        public void Import_AdditionalAdvisorFile_PreservesTheRelativePathWithoutEditingXml()
        {
            using var project = CreateAudioProject();
            var extra = Clips(project).Single(clip => clip.Field.IsMediaDirectory);
            ContentEditorAudioEdits.Import(project, extra, Recording("other.wav"), false);
            var local = Clips(project).Single(clip => clip.Local);
            Assert.That(local.Address, Is.EqualTo("Pack/Notifications/report.wav"));
            Assert.That(local.Field.Document.IsDirty, Is.False);
        }

        [Test]
        public void Import_IncompatibleNamedFile_KeepsTheExistingRecording()
        {
            using var project = CreateAudioProject();
            var original = Clips(project).Single(clip => clip.Field.MemberName == "Audio");
            Assert.Throws<ArgumentException>(() =>
                ContentEditorAudioEdits.Import(project, original, Recording("wrong.ogg"), false)
            );
            Assert.That(File.ReadAllText(original.FilePath), Is.EqualTo("base"));
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void Restore_ReopenedRecordingEditedExternally_PreservesTheNewBytes()
        {
            using var project = CreateAudioProject();
            InstallClick();
            ContentEditorAudioEdits.Import(project, Click(project), Recording("mine.wav"), false);
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );
            var row = Click(reopened);
            DateTime timestamp = File.GetLastWriteTimeUtc(row.FilePath);
            File.WriteAllText(row.FilePath, "external");
            File.SetLastWriteTimeUtc(row.FilePath, timestamp);

            Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(reopened, row));

            Assert.That(File.ReadAllText(row.FilePath), Is.EqualTo("external"));
            Assert.That(reopened.IsDirty, Is.False);
        }

        [Test]
        public void Import_OverrideCreatedWhileChoosingAFile_PreservesTheExternalRecording()
        {
            using var project = CreateAudioProject();
            InstallClick();
            var row = Click(project);
            string target = Path.Combine(
                project.ProjectRootPath,
                "Content",
                ApplicationSounds.Select + ".wav"
            );
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, "external");

            Assert.Throws<IOException>(() =>
                ContentEditorAudioEdits.Import(project, row, Recording("mine.wav"), false)
            );

            Assert.That(File.ReadAllText(target), Is.EqualTo("external"));
        }

        [Test]
        public void Import_HigherPriorityFileAppears_DoesNotWriteAnUnusedOverride()
        {
            using var project = CreatePackWithConfirmation(ApplicationSounds.Select, ".ogg");
            string stem = Path.Combine(project.PackRootPath, ApplicationSounds.Select);
            File.Delete(stem + ".wav");
            var row = Click(project);
            File.WriteAllText(stem + ".wav", "external");

            Assert.Throws<IOException>(() =>
                ContentEditorAudioEdits.Import(project, row, Recording("mine.ogg"), false)
            );

            Assert.That(File.Exists(stem + ".ogg"), Is.False);
            Assert.That(project.IsDirty, Is.False);
        }

        [Test]
        public void Import_ApplicationSound_ChangesOnlyTheModsRecording()
        {
            using var project = CreateAudioProject();
            string original = InstallClick();
            string[] before = project.Documents.Select(document => document.Text).ToArray();

            ContentEditorAudioEdits.Import(project, Click(project), Recording("click.wav"), false);
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );

            Assert.That(File.ReadAllText(Click(reopened).FilePath), Is.EqualTo("click.wav"));
            Assert.That(File.ReadAllText(original), Is.EqualTo("original"));
            CollectionAssert.AreEqual(before, reopened.Documents.Select(document => document.Text));
        }

        [TestCase("Pack/" + ApplicationSounds.Select, ".wav")]
        [TestCase(ApplicationSounds.Select + ".wav", ".ogg")]
        [TestCase("Pack/./Application/MainMenu/Audio/select.wav", ".wav")]
        [TestCase("Pack/Application/MainMenu/Audio/../Audio/select", ".wav")]
        [TestCase("Pack/Application/MainMenu/Audio//select", ".wav")]
        public void Restore_AnotherAddressRequiresTheFile_KeepsBothRecordings(
            string confirmation,
            string installedFormat
        )
        {
            using var project = CreatePackWithConfirmation(confirmation, installedFormat);
            var click = Click(project);

            Assert.That(click.SharedUses, Is.EqualTo(2));
            Assert.That(click.CanRestore, Is.False);
            Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(project, click));
            Assert.That(File.ReadAllText(click.FilePath), Is.EqualTo("pack"));
        }

        [Test]
        public void Import_SharedVoiceRecording_CountsRepeatedTracksAndTacticalUses()
        {
            using var project = CreateAudioProject();
            var voice = Clips(project)
                .Single(clip => clip.Field.IsFixedCue && clip.Address == "Pack/Audio/first");
            ContentEditorAudioEdits.Import(project, voice, Recording("voice.wav"), false);

            var track = Tracks(project)[0];

            Assert.That(track.SharedUses, Is.EqualTo(5));
            Assert.That(track.RestoresSharedFile, Is.True);
            Assert.That(track.ReplacesSharedFile, Is.False);
        }

        [TestCase("BackgroundAudioPath")]
        [TestCase("OfficerVoicePath")]
        public void Restore_StartingMessageRequiresOverride_KeepsTheRecording(string member)
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<Factions><Faction><InstanceID>fixture</InstanceID><Messages><Entry><Key>Advice</Key>"
                    + "<Value><ArrayOfMessage><Message><Type>Advice</Type><Title>Advice</Title>"
                    + $"<{member}>Pack/{ApplicationSounds.Select}</{member}>"
                    + "</Message></ArrayOfMessage></Value></Entry></Messages></Faction></Factions>"
            );
            InstallClick();
            using var project = CreateWorkingProject();
            ContentEditorAudioEdits.Import(project, Click(project), Recording("click.wav"), false);

            var click = Click(project);
            Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(project, click));
            Assert.That(File.ReadAllText(click.FilePath), Is.EqualTo("click.wav"));
        }

        [TestCase("RecipientFactionInstanceID='A'", "<Droid Audio='select'/>", true)]
        [TestCase(
            "RecipientFactionInstanceID='A'",
            "<Protocol><Audio>select</Audio></Protocol>",
            true
        )]
        [TestCase("RecipientFactionInstanceID='B'", "<Droid Audio='select'/>", false)]
        [TestCase(
            "RecipientFactionInstanceID='B'",
            "<Droid Audio='Pack/Application/MainMenu/Audio/select'/>",
            true
        )]
        [TestCase("RecipientFactionBinding='receiver'", "<Protocol Audio='select'/>", true)]
        [TestCase(
            "RecipientFactionInstanceID='A'",
            "<Droid Audio='select' AudioPath='Pack/other'/>",
            false
        )]
        public void Restore_EventAdvisorRecording_ProtectsTheEffectiveFile(
            string recipient,
            string cue,
            bool usesOverride
        )
        {
            const string root = "Pack/Application/MainMenu/Audio";
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID></FactionTheme>"
                    + $"<FactionTheme><FactionInstanceID>A</FactionInstanceID><StrategyAdvisor><AudioRoot>{root}</AudioRoot></StrategyAdvisor></FactionTheme>"
                    + "<FactionTheme><FactionInstanceID>B</FactionInstanceID><StrategyAdvisor><AudioRoot>Pack/other</AudioRoot></StrategyAdvisor></FactionTheme></FactionThemes>"
            );
            WriteFixtureFile(
                "Data/units.xml",
                $"<GameEvents><GameEvent ID='arrival'><Actions><SendMessage {recipient}>"
                    + $"<AdvisorNotification>{cue}</AdvisorNotification></SendMessage></Actions></GameEvent></GameEvents>"
            );
            InstallClick();
            using var project = CreateWorkingProject();
            ContentEditorAudioEdits.Import(project, Click(project), Recording("click.wav"), false);

            var click = Click(project);
            Assert.That(click.CanRestore, Is.EqualTo(!usesOverride));
            if (usesOverride)
                Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(project, click));
            else
                ContentEditorAudioEdits.Restore(project, click);
            Assert.That(File.Exists(click.FilePath), Is.EqualTo(usesOverride));
        }

        [Test]
        public void Restore_AssignmentsChangedSinceDisplay_LeavesTheFileInPlace()
        {
            using var project = CreatePackWithConfirmation("Pack/Audio/other", ".wav");
            var click = Click(project);
            var confirmation = Clips(project)
                .Single(item => item.Field.MemberName == "StopConstructionSoundPath");
            project.SetField(confirmation.Field, ApplicationSounds.Select);

            Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(project, click));
            Assert.That(File.ReadAllText(click.FilePath), Is.EqualTo("pack"));
        }

        [Test]
        public void Restore_UnlistedTacticalCueRequiresOverride_KeepsTheRecording()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<SpaceCombat><SoundEffects><Cue Name='TargetLocked'><Paths>"
                    + $"<Path>Pack/{ApplicationSounds.Select}</Path>"
                    + "</Paths></Cue></SoundEffects></SpaceCombat></FactionTheme></FactionThemes>"
            );
            InstallClick();
            using var project = CreateWorkingProject();
            string file = Path.Combine(project.PackRootPath, ApplicationSounds.Select + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "pack");
            var click = Click(project);

            Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(project, click));
            Assert.That(File.ReadAllText(file), Is.EqualTo("pack"));
        }

        [Test]
        public void Restore_AnotherScreenStartsUsingTheOverride_PreservesTheRecording()
        {
            using var project = CreatePackWithConfirmation(ApplicationSounds.Select, ".wav");
            var row = Click(project);
            var confirmation = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => record.GetFields())
                .Single(field => field.MemberName == "StopConstructionSoundPath");
            project.SetField(confirmation, "Pack/" + ApplicationSounds.Select);

            Assert.Throws<IOException>(() => ContentEditorAudioEdits.Restore(project, row));

            Assert.That(File.ReadAllText(row.FilePath), Is.EqualTo("pack"));
        }

        [Test]
        public void Restore_DifferentFileNameCase_ProtectsOnlySharedRecordings()
        {
            const string address = "Pack/" + ApplicationSounds.Select + ".WAV";
            using var project = CreatePackWithConfirmation(address, ".wav");
            string other = Path.Combine(project.PackRootPath, ApplicationSounds.Select + ".WAV");
            bool shared = File.Exists(other);
            if (!shared)
                File.WriteAllText(other, "separate");

            var row = Click(project);

            Assert.That(row.CanRestore, Is.EqualTo(!shared));
            Assert.That(row.SharedUses, Is.EqualTo(shared ? 2 : 1));
        }

        [Test]
        public void Import_MixedCaseAfterRestore_DiscardRecoversSavedFiles()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyAdvisor><AudioRoot>Pack/Voices</AudioRoot><InvalidOrderRejected>"
                    + "<AudioOptions><Audio>voice</Audio><Audio>VOICE.WAV</Audio></AudioOptions>"
                    + "</InvalidOrderRejected></StrategyAdvisor></FactionTheme></FactionThemes>"
            );
            WriteFixtureFile("Voices/voice.wav", "base");
            WriteFixtureFile("Voices/VOICE.WAV", "base");
            using var project = CreateWorkingProject();
            string file = Path.Combine(project.PackRootPath, "Voices", "voice.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "saved");
            ContentEditorAudioEdits.Restore(
                project,
                Clips(project).Single(clip => clip.Index == 0)
            );

            var other = Clips(project).Single(clip => clip.Index == 1);
            ContentEditorAudioEdits.Import(project, other, Recording("new.wav"), false);
            project.DiscardChanges();

            Assert.That(File.ReadAllText(file), Is.EqualTo("saved"));
        }

        [Test]
        public void Restore_AnotherAddressHasAnAlternateFormat_KeepsTheAlternate()
        {
            const string address = "Pack/" + ApplicationSounds.Select;
            using var project = CreatePackWithConfirmation(address, ".wav");
            var alternate = Path.Combine(project.PackRootPath, ApplicationSounds.Select + ".ogg");
            File.WriteAllText(alternate, "alternate");
            var click = Click(project);

            Assert.That(click.CanRestore, Is.True);
            ContentEditorAudioEdits.Restore(project, click);

            Assert.That(
                project.CreateResolver().ResolveFile(address, click.Field.MediaExtensions),
                Is.EqualTo(alternate)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Restore_ApplicationSound_RevealsOriginalAndSupportsUndo(bool mod)
        {
            using var project = mod ? CreateAudioProject() : CreateWorkingProject();
            string original = InstallClick();
            ContentEditorAudioEdits.Import(project, Click(project), Recording("click.wav"), false);
            ContentEditorAudioEdits.Restore(project, Click(project));

            Assert.That(Click(project).FilePath, Is.EqualTo(original));
            Assert.That(project.Undo(), Is.True);
            Assert.That(File.ReadAllText(Click(project).FilePath), Is.EqualTo("click.wav"));
        }

        [TestCase("Pack/Audio/first")]
        [TestCase("Pack/Audio/./first")]
        [TestCase("Pack/Audio/Voices/../first.wav")]
        public void Import_VisualsOnlyMessage_ReplacesSharedAudioWithoutAuthoringMessageData(
            string address
        )
        {
            using var project = CreateMessageProject(address, out var clip);

            ContentEditorAudioEdits.Import(project, clip, Recording("replacement.wav"), false);
            ContentPackEditorStorage.Save(project);

            CollectionAssert.AreEquivalent(
                new[] { "Audio/first.wav" },
                Directory
                    .GetFiles(project.PackRootPath, "*", SearchOption.AllDirectories)
                    .Where(file =>
                        !ContentPackEditorExporter.IsEditorFile(project.PackRootPath, file)
                    )
                    .Select(file =>
                        Path.GetRelativePath(project.PackRootPath, file).Replace('\\', '/')
                    )
            );
        }

        [TestCase("Pack/../Application/first.wav")]
        [TestCase("Pack//Audio/first.wav")]
        public void Import_MessageOutsidePackScope_RejectsReplacement(string address)
        {
            using var project = CreateMessageProject(address, out var clip);

            Assert.Throws<ArgumentException>(() =>
                ContentEditorAudioEdits.Import(project, clip, Recording("replacement.wav"), false)
            );
        }

        [TestCase(
            "StrategyAdvisor",
            "<PlanetaryGarrisonManagementEnabled><Audio/></PlanetaryGarrisonManagementEnabled>"
        )]
        [TestCase(
            "StrategyAdvisor",
            "<PlanetaryGarrisonManagementEnabled><AudioOptions/></PlanetaryGarrisonManagementEnabled>"
        )]
        [TestCase("StrategyBriefing", "<Segments><Segment><Audio/></Segment></Segments>")]
        public void Import_NoAudioRoot_PreloadsTheImportedAddress(string section, string cue)
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + $"<{section}>{cue}</{section}></FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var clip = Clips(project).Single();

            ContentEditorAudioEdits.Import(
                project,
                clip,
                Recording("voice.wav"),
                clip.Field.IsList
            );

            var theme = FactionThemes.Read(clip.Field.Document.Text).Single();
            var paths =
                theme.StrategyBriefing != null
                    ? theme.StrategyBriefing.CreateOpeningPreloadManifest().Audio
                    : theme.StrategyAdvisor.GetManagementAudioPaths();
            Assert.That(paths, Does.Contain("Pack/Assets/voice.wav"));
        }

        [TestCase(nameof(StrategyMusicTheme.NeutralTrackPaths))]
        [TestCase(nameof(StrategyMusicTheme.AdvantageTrackPaths))]
        [TestCase(nameof(StrategyMusicTheme.StrongAdvantageTrackPaths))]
        [TestCase(nameof(StrategyMusicTheme.DisadvantageTrackPaths))]
        public void Import_OmittedStrategyPlaylist_SavesTheSelectedTrack(string member)
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyMusic/></FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var missing = Clips(project).Single(clip => clip.Field.MemberName == member);

            ContentEditorAudioEdits.Import(project, missing, Recording("track.wav"), true);
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.ProjectRootPath
            );

            var clip = Clips(reopened).Single(item => item.Field.MemberName == member);
            var music = FactionThemes.Read(clip.Field.Document.Text).Single().StrategyMusic;
            var track = member switch
            {
                nameof(StrategyMusicTheme.NeutralTrackPaths) => music.NeutralTrackPaths,
                nameof(StrategyMusicTheme.AdvantageTrackPaths) => music.AdvantageTrackPaths,
                nameof(StrategyMusicTheme.StrongAdvantageTrackPaths) =>
                    music.StrongAdvantageTrackPaths,
                _ => music.DisadvantageTrackPaths,
            };
            Assert.That(track, Is.EqualTo(new[] { "Pack/Assets/track.wav" }));
        }

        [TestCase("Pack/Notifications")]
        [TestCase("Application/Notifications")]
        public void Import_EmptyAdvisorName_AssignsARecordingUnderTheAudioRoot(string root)
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyAdvisor><AudioRoot>"
                    + root
                    + "</AudioRoot>"
                    + "<InvalidOrderRejected><Audio/></InvalidOrderRejected>"
                    + "</StrategyAdvisor></FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var clip = Clips(project).Single(item => item.Field.MemberName == "Audio");

            ContentEditorAudioEdits.Import(project, clip, Recording("added.wav"), false);

            var added = Clips(project).Single(item => item.Field.MemberName == "Audio");
            Assert.That(added.Address, Is.EqualTo(root + "/added.wav"));
            Assert.That(File.ReadAllText(added.FilePath), Is.EqualTo("added.wav"));
        }

        /// <summary>
        /// Opens a presentation mod with a single message recording.
        /// </summary>
        /// <param name="address">The authored playback address.</param>
        /// <param name="clip">The corresponding row on the messages page.</param>
        /// <returns>The editable mod.</returns>
        private ContentPackEditorProject CreateMessageProject(
            string address,
            out ContentEditorAudioClip clip
        )
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<MessageDefinitions><MessageDefinition><InstanceID>notice</InstanceID>"
                    + $"<BackgroundAudioPath>{address}</BackgroundAudioPath>"
                    + "</MessageDefinition></MessageDefinitions>"
            );
            var project = CreateAudioProject();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), true);
            clip = new ContentEditorAudioCatalog(project)
                .GetClips(navigation.Find("audio/messages").Fields)
                .Single();
            return project;
        }

        /// <summary>
        /// Provides the baseline selection sound in the isolated application folder.
        /// </summary>
        /// <returns>The installed file, outside the writable project.</returns>
        private string InstallClick()
        {
            string path = Path.Combine(contentRoot, ApplicationSounds.Select + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "original");
            return path;
        }

        /// <summary>
        /// Creates a pack with a menu override and a configurable strategy confirmation.
        /// </summary>
        /// <param name="address">The address used by the strategy confirmation.</param>
        /// <param name="installedFormat">The suffix of the inherited menu recording.</param>
        /// <returns>The editable pack.</returns>
        private ContentPackEditorProject CreatePackWithConfirmation(
            string address,
            string installedFormat
        )
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + $"<ConfirmDialogTheme><StopConstructionSoundPath>{address}</StopConstructionSoundPath>"
                    + "</ConfirmDialogTheme></FactionTheme></FactionThemes>"
            );
            string installed = Path.Combine(
                contentRoot,
                ApplicationSounds.Select + installedFormat
            );
            Directory.CreateDirectory(Path.GetDirectoryName(installed));
            File.WriteAllText(installed, "installed");
            var project = CreateWorkingProject();
            string file = Path.Combine(project.PackRootPath, ApplicationSounds.Select + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "pack");
            return project;
        }

        /// <summary>
        /// Resolves the current menu selection sound after a file edit.
        /// </summary>
        /// <param name="project">The local pack or mod.</param>
        /// <returns>The current effect row.</returns>
        private static ContentEditorAudioClip Click(ContentPackEditorProject project)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), project.Mod?.ClientOnly == true);
            return new ContentEditorAudioCatalog(project)
                .GetClips(navigation.Find("audio/main-menu").Fields)
                .Single(clip => clip.Address == ApplicationSounds.Select);
        }

        /// <summary>
        /// Opens a mod over a fixture with repeated, silent and named recordings.
        /// </summary>
        /// <param name="clientOnly">Whether the project can change recordings only for local playback.</param>
        /// <returns>The fixture-owned project.</returns>
        private ContentPackEditorProject CreateAudioProject(bool clientOnly = true)
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<SpaceCombat><VoiceSet><Cue Name=\"FleetReady\"><Paths><Path/><Path>Pack/Audio/first</Path><Path/></Paths></Cue></VoiceSet></SpaceCombat>"
                    + "<StrategyAdvisor><AudioRoot>Pack/Notifications</AudioRoot>"
                    + "<InvalidOrderRejected><AudioOptions><Audio>first</Audio><Audio>second</Audio></AudioOptions></InvalidOrderRejected>"
                    + "<PlanetaryGarrisonManagementEnabled><Audio>enabled</Audio></PlanetaryGarrisonManagementEnabled></StrategyAdvisor>"
                    + "<StrategyMusic><NeutralTrackPaths><string>Pack/Audio/first</string><string>Pack/Audio/first</string></NeutralTrackPaths><AdvantageTrackPath>Pack/Audio/first</AdvantageTrackPath><DisadvantageTrackPath>Pack/Audio/first</DisadvantageTrackPath></StrategyMusic>"
                    + "</FactionTheme></FactionThemes>"
            );
            WriteFixtureFile("Audio/first.wav", "base");
            WriteFixtureFile("Notifications/enabled.wav", "base");
            WriteFixtureFile("Notifications/first.wav", "base");
            WriteFixtureFile("Notifications/second.wav", "base");
            WriteFixtureFile("Notifications/report.wav", "report");
            return ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(ContentFileResolver.ResolveModsRootPath(contentRoot), "recordings"),
                "recordings",
                "Recordings",
                "1.0.0",
                asMod: true,
                clientOnly: clientOnly
            );
        }

        /// <summary>
        /// Resolves the effective recordings after an edit or undo.
        /// </summary>
        /// <param name="project">The open mod.</param>
        /// <returns>The current theme clips.</returns>
        private static ContentEditorAudioClip[] Clips(ContentPackEditorProject project)
        {
            var theme = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == nameof(FactionTheme));
            var fields = theme
                .GetFields()
                .Where(field => field.MediaType == ContentPackEditorMediaType.Audio)
                .ToArray();
            return new ContentEditorAudioCatalog(project).GetClips(fields).ToArray();
        }

        /// <summary>
        /// Selects the ordered background rotation.
        /// </summary>
        /// <param name="project">The open mod.</param>
        /// <returns>The current playlist slots.</returns>
        private static ContentEditorAudioClip[] Tracks(ContentPackEditorProject project) =>
            Clips(project)
                .Where(clip => clip.Category == ContentEditorAudioGroup.BackgroundMusic)
                .ToArray();

        /// <summary>
        /// Reads the menu assignment from the current catalog after an edit or reset.
        /// </summary>
        /// <param name="project">The project that owns the menu.</param>
        /// <returns>The effective menu recording.</returns>
        private static ContentEditorAudioClip MenuMusic(ContentPackEditorProject project)
        {
            var field = project
                .GetCatalogs()
                .Single(catalog => catalog.Document.IsModPackOverlay)
                .DocumentRecord.GetField(nameof(ContentPackDefinition.MainMenuMusicPath));
            return new ContentEditorAudioCatalog(project).GetFieldClips(field).Single();
        }

        /// <summary>
        /// Creates a file outside both pack layers for import.
        /// </summary>
        /// <param name="name">The name and test contents of the recording.</param>
        /// <returns>The file to import.</returns>
        private string Recording(string name)
        {
            string path = Path.Combine(Path.GetDirectoryName(contentRoot), name);
            File.WriteAllText(path, name);
            return path;
        }
    }
}
