using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorAudioCatalogTests : ContentPackEditorTestBase
    {
        [Test]
        public void GetClips_ExplicitlySilentVoiceSlot_LeavesItOutOfUnassignedClips()
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<SpaceCombat><VoiceSet><Cue Name='FleetReady'><Paths><Path/></Paths></Cue>"
                    + "</VoiceSet></SpaceCombat></FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var field = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == nameof(FactionTheme))
                .GetFields()
                .Single(item => item.IsTacticalCue);

            var clip = new ContentEditorAudioCatalog(project).GetClips(new[] { field }).Single();

            Assert.That(clip.FileName, Is.EqualTo("Silence"));
            Assert.That(clip.IsUnassigned, Is.False);
        }

        [TestCase(false, 2)]
        [TestCase(true, 1)]
        public void GetClips_PackAndApplicationAddresses_CountsOnlyAffectedScreens(
            bool mod,
            int expected
        )
        {
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + $"<ConfirmDialogTheme><StopConstructionSoundPath>Pack/{ApplicationSounds.Select}</StopConstructionSoundPath>"
                    + "</ConfirmDialogTheme></FactionTheme></FactionThemes>"
            );
            WriteFixtureFile(ApplicationSounds.Select + ".wav", "shared");
            using var project = mod
                ? ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    "base-pack",
                    Path.Combine(contentRoot, "sounds"),
                    "sounds",
                    "Sounds",
                    "1.0.0",
                    asMod: true,
                    clientOnly: true
                )
                : CreateWorkingProject();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), mod);
            var click = new ContentEditorAudioCatalog(project)
                .GetClips(navigation.Find("audio/main-menu").Fields)
                .Single(item => item.Address == ApplicationSounds.Select);

            Assert.That(click.SharedUses, Is.EqualTo(expected));
        }

        [TestCase("Pack/Audio/first.wav", null, 2)]
        [TestCase("Pack\\Audio\\first.wav", null, 2)]
        [TestCase("Pack/Audio/first.ogg", null, 2)]
        [TestCase("Pack/Audio/first.ogg", ".wav", 1)]
        [TestCase("Pack/Audio/first.wav", ".ogg", 2)]
        [TestCase("Pack/Other/first.wav", null, 1)]
        [TestCase("Pack/Audio/./first.wav", null, 2)]
        public void GetClips_AlternateMessageAddress_CountsAssignmentsAffectedByReplacement(
            string address,
            string localFormat,
            int expected
        )
        {
            WriteFixtureFile(
                "Data/units.xml",
                "<MessageDefinitions><MessageDefinition><InstanceID>notice</InstanceID>"
                    + "<BackgroundAudioPath>Pack/Audio/first</BackgroundAudioPath></MessageDefinition>"
                    + "<MessageDefinition><InstanceID>other</InstanceID>"
                    + "<BackgroundAudioPath>"
                    + address
                    + "</BackgroundAudioPath></MessageDefinition></MessageDefinitions>"
            );
            WriteFixtureFile("Audio/first.wav", "wave");
            WriteFixtureFile("Audio/first.ogg", "ogg");
            using var project = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(contentRoot, "messages"),
                "notifications",
                "Notifications",
                "1.0.0",
                asMod: true,
                clientOnly: true
            );
            if (localFormat != null)
            {
                string file = Path.Combine(project.PackRootPath, "Audio/first" + localFormat);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, "local");
            }
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), true);

            var clips = new ContentEditorAudioCatalog(project).GetClips(
                navigation.Find("audio/messages").Fields
            );

            var row = clips.Single(clip => Path.HasExtension(clip.Address));
            Assert.That(row.SharedUses, Is.EqualTo(expected));
        }

        [TestCase(false, "", "Pack/Voices/variant")]
        [TestCase(true, "", "Pack/Voices/named")]
        [TestCase(true, "<AudioPath>Pack/custom</AudioPath>", "Pack/custom")]
        [TestCase(false, "<AudioPath>Pack/custom</AudioPath>", "Pack/custom")]
        public void GetClips_OverlappingAdvisorAssignments_ShowsTheRecordingUsedForPlayback(
            bool notification,
            string explicitPath,
            string expected
        )
        {
            string assignment =
                "<Audio>named</Audio><AudioOptions><Audio>variant</Audio></AudioOptions>"
                + explicitPath;
            string animation = notification
                ? "<Notifications><StrategyAdvisorNotificationTheme><NotificationType>FieldPersonnel</NotificationType><Droid>"
                    + assignment
                    + "</Droid></StrategyAdvisorNotificationTheme></Notifications>"
                : "<InvalidOrderRejected>" + assignment + "</InvalidOrderRejected>";
            WriteFixtureFile(
                "Data/neutral.xml",
                "<FactionThemes><FactionTheme><FactionInstanceID>DEFAULT</FactionInstanceID>"
                    + "<StrategyAdvisor><AudioRoot>Pack/Voices</AudioRoot>"
                    + animation
                    + "</StrategyAdvisor></FactionTheme></FactionThemes>"
            );
            using var project = CreateWorkingProject();
            var fields = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Single(record => record.Kind == nameof(FactionTheme))
                .GetFields()
                .Where(field => field.MediaType == ContentPackEditorMediaType.Audio)
                .ToArray();

            var clips = new ContentEditorAudioCatalog(project).GetClips(fields);

            Assert.That(clips.Single().Address, Is.EqualTo(expected));
        }
    }
}
