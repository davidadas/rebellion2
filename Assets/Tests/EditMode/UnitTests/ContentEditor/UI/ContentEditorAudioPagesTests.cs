using System.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    public sealed class ContentEditorAudioPagesTests : ContentPackEditorTestBase
    {
        [Test]
        public void Create_AudioAbsentFromThemes_StillOffersApplicationSounds()
        {
            using var project = CreateWorkingProject();

            CollectionAssert.AreEqual(
                new[] { "audio/main-menu", "audio/loading", "audio/strategy" },
                Audio(project).Children.Select(page => page.Key)
            );
        }

        [Test]
        public void Create_NewFaction_OffersFighterSelectionWithoutWritingEmptyCues()
        {
            using var project = CreateTacticalProject();
            var faction = project.AddFaction();
            var theme = Theme(project, faction.ID);
            string before = theme.Element.ToString();

            var selection = Cue(project, faction.ID, "FighterSelection");

            Assert.That(selection.Address, Is.Null);
            Assert.That(theme.Element.ToString(), Is.EqualTo(before));
        }

        [Test]
        public void Create_NewFaction_SavesTheSelectionCueOnTheCorrectTheme()
        {
            using var project = CreateTacticalProject();
            var faction = project.AddFaction();
            var selection = Cue(project, faction.ID, "FighterSelection");

            project.SetAudioClip(selection.Field, 0, "Pack/Audio/shared.wav");
            ContentPackEditorStorage.Save(project);

            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            Assert.That(
                Cue(reopened, faction.ID, "FighterSelection").Address,
                Is.EqualTo("Pack/Audio/shared.wav")
            );
            Assert.That(Cue(reopened, "DEFAULT", "FighterSelection").Address, Is.Null);
        }

        [Test]
        public void Create_FirstVoiceAssigned_LeavesTheOtherVoiceAvailable()
        {
            using var project = CreateTacticalProject();
            string id = project.AddFaction().ID;
            var first = Cue(project, id, "FleetReady");

            project.SetAudioClip(first.Field, 0, "Pack/Audio/shared.wav");

            Assert.That(Cue(project, id, "ShipDestroyed").Address, Is.Null);
            Assert.That(
                Cue(project, id, "FleetReady").Address,
                Is.EqualTo("Pack/Audio/shared.wav")
            );
        }

        [Test]
        public void Create_FactionWithNoSoundOverrides_UsesTheSharedVariants()
        {
            using var project = CreateTacticalProject();

            var sound = Cue(project, "A", "SmallExplosion");

            Assert.That(sound.Status, Is.EqualTo("Default"));
            Assert.That(sound.Address, Is.EqualTo("Pack/Audio/shared.wav"));
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void Create_ResettingASavedFactionEffect_RevealsTheDefaultAgain()
        {
            using var project = CreateTacticalProject();
            var sound = Cue(project, "A", "SmallExplosion");
            project.SetAudioClip(sound.Field, 1, "Pack/Audio/local.wav");
            ContentPackEditorStorage.Save(project);
            using var reopened = ContentPackEditorStorage.OpenFolder(
                contentRoot,
                project.PackRootPath
            );
            var edited = Cue(reopened, "A", "SmallExplosion");

            reopened.ResetFieldToInherited(edited.Field);

            var restored = Cue(reopened, "A", "SmallExplosion");
            Assert.IsTrue(restored.UsesDefault);
            CollectionAssert.AreEqual(new[] { "Pack/Audio/shared.wav" }, restored.Field.Values);
            Assert.That(
                Cue(reopened, "A", "FleetReady").Address,
                Is.EqualTo("Pack/Audio/shared.wav")
            );
        }

        [Test]
        public void Create_ResettingTheFirstVoice_LeavesAnUnassignedSlot()
        {
            using var project = CreateTacticalProject();
            var voice = Cue(project, "B", "FleetReady");
            project.SetAudioClip(voice.Field, 0, "Pack/Audio/local.wav");

            project.ResetFieldToInherited(Cue(project, "B", "FleetReady").Field);

            Assert.That(Cue(project, "B", "FleetReady").Address, Is.Null);
            Assert.That(Theme(project, "B").Element.Element("SpaceCombat"), Is.Null);
        }

        [Test]
        public void Create_AppendingToASharedEffect_ChangesOnlyTheSelectedFaction()
        {
            using var project = CreateTacticalProject();
            var sound = Cue(project, "A", "SmallExplosion");

            project.SetAudioClip(sound.Field, 1, "Pack/Audio/local.wav");

            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/shared.wav", "Pack/Audio/local.wav" },
                Cue(project, "A", "SmallExplosion").Field.Values
            );
            CollectionAssert.AreEqual(
                new[] { "Pack/Audio/shared.wav" },
                Cue(project, "DEFAULT", "SmallExplosion").Field.Values
            );
            Assert.That(project.Undo(), Is.True);
            Assert.That(Cue(project, "A", "SmallExplosion").Status, Is.EqualTo("Default"));
        }

        [Test]
        public void Create_UnusedEffectNames_OffersOnlyThePlayableSelectionWithoutEditingXml()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<SpaceCombat><SoundEffects>"
                    + "<Cue Name='EmpireFighterSelection'><Paths><Path>Pack/old</Path></Paths></Cue>"
                    + "<Cue Name='AllianceFighterSelection'><Paths><Path>Pack/old</Path></Paths></Cue>"
                    + "<Cue Name='TargetLocked'><Paths><Path>Pack/lock</Path></Paths></Cue>"
                    + "<Cue Name='998'><Paths><Path>Pack/unknown</Path></Paths></Cue>"
                    + "</SoundEffects></SpaceCombat></FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var theme = Theme(project, "DEFAULT");
            string initial = theme.Element.ToString();

            var page = Audio(project).Children.Single(row => row.Key == "audio/tactical");

            CollectionAssert.AreEqual(
                new[] { "FighterSelection" },
                page.Fields.Select(field => (string)field.Container.Attribute("Name"))
            );
            Assert.That(theme.Element.ToString(), Is.EqualTo(initial));
        }

        /// <summary>
        /// Seeds a shared sound and faction voices in separate themes.
        /// </summary>
        /// <returns>The derived working pack.</returns>
        private ContentPackEditorProject CreateTacticalProject()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<SpaceCombat><SoundEffects><Cue Name='SmallExplosion'><Paths><Path>Pack/Audio/shared.wav</Path></Paths></Cue></SoundEffects></SpaceCombat></FactionTheme>"
                    + "<FactionTheme><FactionInstanceID>A</FactionInstanceID><SpaceCombat><VoiceSet>"
                    + "<Cue Name='FleetReady'><Paths><Path>Pack/Audio/shared.wav</Path></Paths></Cue>"
                    + "<Cue Name='ShipDestroyed'><Paths><Path>Pack/Audio/shared.wav</Path></Paths></Cue>"
                    + "</VoiceSet></SpaceCombat></FactionTheme><FactionTheme><FactionInstanceID>B</FactionInstanceID></FactionTheme></FactionThemes>"
            );
            WriteFixtureFile("Audio/shared.wav", "shared");
            WriteFixtureFile("Audio/local.wav", "local");
            return CreateWorkingProject();
        }

        /// <summary>
        /// Locates the audio pages from the current project records.
        /// </summary>
        /// <param name="project">The open project.</param>
        /// <returns>The Audio branch.</returns>
        private static ContentEditorTreeNode Audio(ContentPackEditorProject project)
        {
            var catalogs = project.GetCatalogs();
            return ContentEditorAudioPages.Create(
                catalogs
                    .Single(catalog => catalog.Document.Address == "Pack/pack.xml")
                    .DocumentRecord,
                catalogs
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Kind == nameof(FactionTheme))
                    .ToArray(),
                catalogs,
                new System.Collections.Generic.Dictionary<string, string>(),
                project.Mod?.ClientOnly == true
            );
        }

        /// <summary>
        /// Finds a faction theme by its configured instance identifier.
        /// </summary>
        /// <param name="project">The open project.</param>
        /// <param name="id">The faction instance identifier.</param>
        /// <returns>The editable theme.</returns>
        private static ContentPackEditorRecord Theme(ContentPackEditorProject project, string id) =>
            project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record =>
                    record.Kind == nameof(FactionTheme)
                    && (string)record.Element.Element("FactionInstanceID") == id
                );

        /// <summary>
        /// Resolves the first slot of the named cue on the tactical page.
        /// </summary>
        /// <param name="project">The open project.</param>
        /// <param name="id">The faction instance identifier.</param>
        /// <param name="cue">The requested tactical cue.</param>
        /// <returns>The recording or unassigned slot.</returns>
        private static ContentEditorAudioClip Cue(
            ContentPackEditorProject project,
            string id,
            string cue
        )
        {
            var theme = Theme(project, id);
            var page = Audio(project).Children.Single(item => item.Key == "audio/tactical");
            var field = page.Fields.Single(item =>
                item.Record.Element == theme.Element
                && (string)item.Container.Attribute("Name") == cue
            );
            return new ContentEditorAudioCatalog(project).GetFieldClips(field).First();
        }
    }
}
