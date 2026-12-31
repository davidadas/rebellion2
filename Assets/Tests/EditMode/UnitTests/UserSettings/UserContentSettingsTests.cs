using NUnit.Framework;

namespace Rebellion.Tests.UserSettings
{
    [TestFixture]
    public sealed class UserContentSettingsTests
    {
        [Test]
        public void GetModProjectFolders_ReorderedAfterReload_KeepsFoldersWithTheirMods()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder(
                "pack",
                new[] { "a", "b" },
                new[] { "1.0.0", "1.0.0" },
                "1.0.0",
                modProjectFolders: new[] { "work", "" }
            );
            var reopened = UnityEngine.JsonUtility.FromJson<UserContentSettings>(
                UnityEngine.JsonUtility.ToJson(settings)
            );
            Assert.That(
                reopened.GetModProjectFolders("pack", "1.0.0", new[] { "b", "a", "c" }),
                Is.EqualTo(new[] { "", "work", "" })
            );
        }

        [Test]
        public void GetModProjectFolders_IncompleteFolderList_KeepsRecordedProjectWithItsMod()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder(
                "pack",
                new[] { "a", "b" },
                packVersion: "1.0.0",
                modProjectFolders: new[] { "work" }
            );

            var folders = settings.GetModProjectFolders("pack", "1.0.0", new[] { "b", "a", "c" });

            Assert.That(folders, Is.EqualTo(new[] { "", "work", "" }));
        }

        [Test]
        public void GetModProjectFolders_MissingModIDs_DoesNotAssignAnOrphanedFolder()
        {
            UserContentSettings settings = new()
            {
                ModLoadOrders = new[]
                {
                    new ContentModOrderPreference
                    {
                        PackID = "pack",
                        ModProjectFolders = new[] { "work" },
                    },
                },
            };

            var folders = settings.GetModProjectFolders("pack", "1.0.0", new[] { "a" });

            Assert.That(folders, Is.EqualTo(new[] { "" }));
        }

        [TestCase("1.0.7")]
        [TestCase("1.0.8")]
        public void SetActivePack_SwitchAwayAndRoundTrip_RemembersLastSelectedRelease(
            string version
        )
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder("pack", System.Array.Empty<string>(), packVersion: "1.0.7");
            settings.SetModLoadOrder("pack", System.Array.Empty<string>(), packVersion: "1.0.8");
            settings.SetActivePack("pack", version, "scenario");
            settings.SetActivePack("other", "1.0.0", null);
            var reopened = UnityEngine.JsonUtility.FromJson<UserContentSettings>(
                UnityEngine.JsonUtility.ToJson(settings)
            );
            reopened.Normalize();
            Assert.That(reopened.GetPackVersion("pack"), Is.EqualTo(version));
        }

        [Test]
        public void Normalize_LegacyActiveReleaseDiffersFromLastOrder_PreservesActiveSelection()
        {
            UserContentSettings settings = new()
            {
                ActivePackID = "pack",
                ActivePackVersion = "1.0.7",
            };
            settings.SetModLoadOrder("pack", System.Array.Empty<string>(), packVersion: "1.0.8");
            settings.Normalize();
            settings.SetActivePack("other", "1.0.0", null);
            Assert.That(settings.GetPackVersion("pack"), Is.EqualTo("1.0.7"));
        }

        [Test]
        public void SetPackVersion_RemovedRelease_DoesNotRestoreItsHistoricalOrderPin()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder("pack", new[] { "mod" }, new[] { "1.0.0" }, "1.0.7");
            settings.SetPackVersion("pack", null);
            settings.Normalize();
            Assert.That(settings.GetPackVersion("pack"), Is.Empty);
            Assert.That(settings.GetModLoadOrder("pack", "1.0.7"), Is.EqualTo(new[] { "mod" }));
        }

        [TestCase("1.0.7", "other")]
        [TestCase("1.0.8", "fotg")]
        public void GetDisabledModsForPack_SavedRelease_OverridesConflictingGlobalFlags(
            string version,
            string disabled
        )
        {
            UserContentSettings settings = new() { DisabledModIDs = new[] { "fotg", "unrelated" } };
            settings.SetModLoadOrder("anniversary", new[] { "fotg" }, new[] { "1.0.0" }, "1.0.7");
            settings.SetModLoadOrder("anniversary", new[] { "other" }, new[] { "1.0.0" }, "1.0.8");

            var result = settings.GetDisabledModsForPack(
                "anniversary",
                version,
                new[] { "fotg", "other", "new" }
            );

            Assert.That(result, Is.EquivalentTo(new[] { disabled, "new" }));
            Assert.That(settings.DisabledModIDs, Is.EqualTo(new[] { "fotg", "unrelated" }));
        }

        [Test]
        public void GetDisabledModsForPack_LegacySelection_UsesOnlyCompatibleGlobalFlags()
        {
            UserContentSettings settings = new()
            {
                DisabledModIDs = new[] { "disabled", "unrelated" },
            };

            var result = settings.GetDisabledModsForPack(
                "pack",
                "1.0.0",
                new[] { "enabled", "disabled", "disabled" }
            );

            Assert.That(result, Is.EqualTo(new[] { "disabled" }));
        }

        [Test]
        public void GetDisabledModsForPack_EmptySavedSelection_LeavesNewlyInstalledModsDisabled()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder("pack", System.Array.Empty<string>(), packVersion: "1.0.0");

            Assert.That(
                settings.GetDisabledModsForPack("pack", "1.0.0", new[] { "new" }),
                Is.EqualTo(new[] { "new" })
            );
        }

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
        public void GetPreferredModOrder_DisabledMod_RetainsPriorityAfterRoundTrip()
        {
            UserContentSettings settings = new();
            settings.SetModLoadOrder(
                "pack",
                new[] { "enabled" },
                new[] { "1.0.0" },
                "1.0.0",
                new[] { "disabled", "enabled" }
            );
            var reopened = UnityEngine.JsonUtility.FromJson<UserContentSettings>(
                UnityEngine.JsonUtility.ToJson(settings)
            );
            reopened.Normalize();
            reopened.SetModLoadOrder("pack", new[] { "enabled" }, new[] { "1.0.0" }, "1.0.0");

            Assert.That(
                reopened.GetPreferredModOrder("pack", "1.0.0"),
                Is.EqualTo(new[] { "disabled", "enabled" })
            );
            Assert.That(
                reopened.GetDisabledModsForPack("pack", "1.0.0", new[] { "disabled", "enabled" }),
                Is.EqualTo(new[] { "disabled" })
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
