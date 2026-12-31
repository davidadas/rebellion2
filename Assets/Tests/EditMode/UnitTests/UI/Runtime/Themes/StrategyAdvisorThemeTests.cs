using NUnit.Framework;
using Rebellion.Game.Messages;

namespace Rebellion.Tests.UI.Runtime.Themes
{
    [TestFixture]
    public class StrategyAdvisorThemeTests
    {
        [TestCase("Pack/Portraits/Report/Motion", false, "Notifications__Report__Motion")]
        [TestCase(@"Pack\Portraits\Alert\Signal\", true, "Notifications__Alert__Signal")]
        [TestCase("Pack/Portraits/Alert/Motion", false, null)]
        [TestCase("Pack/Other/Report/Motion", false, null)]
        [TestCase("Pack/Portraits/Report/Extra/Motion", false, null)]
        [TestCase("Pack/Portraits/Report/", false, null)]
        public void GetModelClipForDirectory_ExplicitPath_MatchesOnlyTheConfiguredRole(
            string path,
            bool droid,
            string expected
        )
        {
            var theme = new StrategyAdvisorTheme
            {
                AnimationImageRoot = "Pack/Portraits/",
                ProtocolModelPath = "Pack/Report",
                DroidModelPath = "Pack/Alert",
            };
            Assert.AreEqual(expected, theme.GetModelClipForDirectory(path, droid));
        }

        [TestCase(true, "Notifications__Alert__Signal")]
        [TestCase(false, "Notifications__Report__Signal")]
        public void GetModelClip_ConfiguredRole_ResolvesItsOwnClip(bool droid, string expected)
        {
            StrategyAdvisorTheme theme = new()
            {
                DroidModelPath = "Pack/Alert",
                ProtocolModelPath = "Pack/Report",
            };

            Assert.AreEqual(expected, theme.GetModelClip("Signal", droid));
        }

        [Test]
        public void GetModelClip_OnlyDroidConfigured_KeepsProtocolImagePlayback()
        {
            StrategyAdvisorTheme theme = new() { DroidModelPath = "Pack/Alert" };

            Assert.IsNull(theme.GetModelClip("Signal", false));
        }

        [Test]
        public void CreateOpeningPreloadManifest_ModelBriefing_LoadsOpeningAndSkipVoicesOnly()
        {
            StrategyBriefingTheme theme = new()
            {
                UseProtocolModel = true,
                AudioRoot = "Pack/Voices",
                Skip = new() { Animation = "Skip", Audio = "Skip" },
            };
            theme.Segments.Add(new() { Animation = "Opening", Audio = "Opening" });
            theme.Segments.Add(new() { Animation = "Next", Audio = "Next" });

            ContentPreloadManifest manifest = theme.CreateOpeningPreloadManifest();

            CollectionAssert.IsEmpty(manifest.TextureDirectories);
            CollectionAssert.AreEqual(
                new[] { "Pack/Voices/Opening", "Pack/Voices/Skip" },
                manifest.Audio
            );
        }

        [Test]
        public void CreateSegmentPreloadManifest_ModelBriefing_KeepsOnlySegmentVoice()
        {
            StrategyBriefingTheme theme = new()
            {
                UseProtocolModel = true,
                AudioRoot = "Pack/Voices",
            };
            ContentPreloadManifest manifest = theme.CreateSegmentPreloadManifest(
                new StrategyBriefingSegmentTheme { Animation = "Next", Audio = "Next" }
            );

            CollectionAssert.IsEmpty(manifest.TextureDirectories);
            CollectionAssert.AreEqual(new[] { "Pack/Voices/Next" }, manifest.Audio);
        }

        [TestCase(@"Pack\Voices", @"Reports\ok", "Pack/Voices/Reports/ok")]
        [TestCase(@"Pack\Voices", @"Application\Audio\ok", "Application/Audio/ok")]
        [TestCase(null, @"Pack\Voices\ok", "Pack/Voices/ok")]
        public void GetAudioPath_WindowsSeparators_ResolvesTheScopedRecording(
            string root,
            string audio,
            string expected
        )
        {
            var theme = new StrategyAdvisorTheme { AudioRoot = root };

            Assert.That(theme.GetAudioPath(audio), Is.EqualTo(expected));
        }

        [Test]
        public void GetNotification_GeneralNotification_ReturnsSemanticPresentation()
        {
            StrategyAdvisorNotificationTheme expected = new StrategyAdvisorNotificationTheme
            {
                NotificationType = AdvisorNotificationType.Maintenance,
            };
            StrategyAdvisorTheme theme = new StrategyAdvisorTheme();
            theme.Notifications.Add(expected);

            StrategyAdvisorNotificationTheme notification = theme.GetNotification(
                AdvisorNotificationType.Maintenance,
                null,
                AdvisorSubjectNotification.None
            );

            Assert.AreSame(expected, notification);
        }

        [Test]
        public void GetNotification_KnownSubject_ReturnsSubjectPresentation()
        {
            StrategyAdvisorNotificationTheme expected = new StrategyAdvisorNotificationTheme
            {
                SubjectTypeID = "subject-type",
                SubjectNotification = AdvisorSubjectNotification.Captured,
            };
            StrategyAdvisorTheme theme = new StrategyAdvisorTheme();
            theme.Notifications.Add(expected);

            StrategyAdvisorNotificationTheme notification = theme.GetNotification(
                AdvisorNotificationType.None,
                "subject-type",
                AdvisorSubjectNotification.Captured
            );

            Assert.AreSame(expected, notification);
        }

        [Test]
        public void GetNotification_UnconfiguredSubject_ReturnsDefaultSubjectPresentation()
        {
            StrategyAdvisorNotificationTheme expected = new StrategyAdvisorNotificationTheme
            {
                SubjectNotification = AdvisorSubjectNotification.Report,
            };
            StrategyAdvisorTheme theme = new StrategyAdvisorTheme();
            theme.Notifications.Add(expected);

            StrategyAdvisorNotificationTheme notification = theme.GetNotification(
                AdvisorNotificationType.None,
                "unconfigured-subject-type",
                AdvisorSubjectNotification.Report
            );

            Assert.AreSame(expected, notification);
        }

        [Test]
        public void GetFramePath_AdvisorTheme_ReturnsRoleResourceAndFramePath()
        {
            StrategyAdvisorTheme theme = new StrategyAdvisorTheme
            {
                AnimationImageRoot =
                    "Pack/Factions/Example/Strategy/Advisor/Animations/Notifications",
            };

            string path = theme.GetFramePath("Standard", 4, true);

            Assert.AreEqual(
                "Pack/Factions/Example/Strategy/Advisor/Animations/Notifications/Alert/Standard/frame-004",
                path
            );
        }

        [Test]
        public void GetFramePath_BriefingTheme_ReturnsResourceAndFramePath()
        {
            StrategyBriefingTheme theme = new StrategyBriefingTheme
            {
                AnimationImageRoot = "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings",
            };

            string path = theme.GetFramePath("Introduction", 12);

            Assert.AreEqual(
                "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings/Introduction/frame-012",
                path
            );
        }

        [Test]
        public void GetAudioPath_AdvisorTheme_ReturnsNamedAudioPath()
        {
            StrategyAdvisorTheme theme = new StrategyAdvisorTheme
            {
                AudioRoot = "Pack/Factions/Example/Strategy/Advisor/Audio/Notifications",
            };

            string path = theme.GetAudioPath("FleetArrived");

            Assert.AreEqual(
                "Pack/Factions/Example/Strategy/Advisor/Audio/Notifications/FleetArrived",
                path
            );
        }

        [Test]
        public void CreateOpeningPreloadManifest_Briefing_ReturnsOpeningAndSkipMedia()
        {
            StrategyBriefingTheme theme = new StrategyBriefingTheme
            {
                AnimationImageRoot = "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings",
                AudioRoot = "Pack/Factions/Example/Strategy/Advisor/Audio/Briefings",
                Skip = new StrategyBriefingSegmentTheme { Animation = "Skip", Audio = "Skip" },
            };
            theme.Segments.Add(
                new StrategyBriefingSegmentTheme
                {
                    Animation = "Introduction",
                    Audio = "Introduction",
                }
            );
            theme.Segments.Add(
                new StrategyBriefingSegmentTheme
                {
                    Animation = "Introduction",
                    Audio = "Introduction",
                }
            );

            ContentPreloadManifest manifest = theme.CreateOpeningPreloadManifest();

            Assert.AreEqual(64, manifest.TexturesPerFrame);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings/Introduction",
                    "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings/Skip",
                },
                manifest.TextureDirectories
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    "Pack/Factions/Example/Strategy/Advisor/Audio/Briefings/Introduction",
                    "Pack/Factions/Example/Strategy/Advisor/Audio/Briefings/Skip",
                },
                manifest.Audio
            );
        }

        [Test]
        public void CreateSegmentPreloadManifest_Segment_ReturnsOnlyRequestedMedia()
        {
            StrategyBriefingTheme theme = new StrategyBriefingTheme
            {
                AnimationImageRoot = "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings",
                AudioRoot = "Pack/Factions/Example/Strategy/Advisor/Audio/Briefings",
            };
            StrategyBriefingSegmentTheme segment = new StrategyBriefingSegmentTheme
            {
                Animation = "PopularSupport",
                Audio = "PopularSupport",
            };

            ContentPreloadManifest manifest = theme.CreateSegmentPreloadManifest(segment);

            CollectionAssert.AreEqual(
                new[]
                {
                    "Pack/Factions/Example/Strategy/Advisor/Animations/Briefings/PopularSupport",
                },
                manifest.TextureDirectories
            );
            CollectionAssert.AreEqual(
                new[] { "Pack/Factions/Example/Strategy/Advisor/Audio/Briefings/PopularSupport" },
                manifest.Audio
            );
        }
    }
}
