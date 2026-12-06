using NUnit.Framework;

namespace Rebellion.Tests.UserSettings
{
    [TestFixture]
    public sealed class UserContentSettingsTests
    {
        [Test]
        public void SetModLoadOrder_DifferentPackReleases_PreservesIndependentSelections()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder("anniversary", new[] { "fotg" }, new[] { "1.0.0" }, "1.0.7");

            settings.SetModLoadOrder("anniversary", new[] { "other" }, new[] { "2.0.0" }, "1.0.8");

            Assert.That(
                settings.GetModLoadOrder("anniversary", "1.0.7"),
                Is.EqualTo(new[] { "fotg" })
            );
            Assert.That(
                settings.GetModVersions("anniversary", "1.0.8"),
                Is.EqualTo(new[] { "2.0.0" })
            );
        }

        [Test]
        public void SetModLoadOrder_LegacyPreference_BindsItToSelectedRelease()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder("anniversary", new[] { "fotg" }, new[] { "1.0.0" });

            settings.SetModLoadOrder("anniversary", new[] { "fotg" }, new[] { "1.0.0" }, "1.0.7");

            Assert.That(settings.ModLoadOrders.Length, Is.EqualTo(1));
            Assert.That(settings.ModLoadOrders[0].PackVersion, Is.EqualTo("1.0.7"));
        }

        [Test]
        public void GetModVersions_PendingOrder_AlignsRememberedReleasesAndNewMods()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder(
                "pack",
                new[] { "first", "second" },
                new[] { "1.0.0", "2.0.0" },
                "1.0.0"
            );

            var versions = settings.GetModVersions(
                "pack",
                "1.0.0",
                new[] { "second", "new", "first" }
            );

            Assert.That(versions, Is.EqualTo(new string[] { "2.0.0", null, "1.0.0" }));
        }

        [Test]
        public void GetPackVersion_ActiveRelease_OverridesLastEditedInactiveRelease()
        {
            UserContentSettings settings = new()
            {
                ActivePackID = "pack",
                ActivePackVersion = "1.0.7",
            };
            settings.SetModLoadOrder("pack", System.Array.Empty<string>(), packVersion: "1.0.8");

            Assert.That(settings.GetPackVersion("pack"), Is.EqualTo("1.0.7"));
        }

        [Test]
        public void SetDisabledModsForPack_SelectedPackChanged_ReplacesSelectedPackAndPreservesOtherPacks()
        {
            UserContentSettings settings = new UserContentSettings
            {
                DisabledModIDs = new[] { "other-pack-mod", "selected-pack-old-mod" },
            };

            settings.SetDisabledModsForPack(
                new[] { "selected-pack-old-mod", "selected-pack-new-mod" },
                new[] { "selected-pack-new-mod", "unknown-mod" }
            );

            CollectionAssert.AreEqual(
                new[] { "other-pack-mod", "selected-pack-new-mod" },
                settings.DisabledModIDs
            );
        }
    }
}
