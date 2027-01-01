using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UserSettingsModel = global::UserSettings;

namespace Rebellion.Tests.Managers
{
    [TestFixture]
    public sealed class UserSettingsManagerTests
    {
        private bool _previousRunInBackground;

        /// <summary>
        /// Captures the application background setting before each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _previousRunInBackground = Application.runInBackground;
        }

        /// <summary>
        /// Restores the application background setting after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Application.runInBackground = _previousRunInBackground;
        }

        [Test]
        public void Load_BackgroundPreference_AppliesPersistedValue()
        {
            WithSettingsFile(path =>
            {
                UserSettingsManager settings = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );
                Application.runInBackground = true;
                settings.Load();
                Assert.IsFalse(Application.runInBackground);

                settings.Settings.Gameplay.RunInBackground = true;
                settings.Save();
                Application.runInBackground = false;

                settings.Load();
                Assert.IsTrue(Application.runInBackground);
            });
        }

        [Test]
        public void PreserveContentSelection_ForgottenPackVersion_DoesNotRestoreHistoricalMods()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string target = Path.Combine(pack.ContentRootPath, "Packs", "target");
                    Directory.CreateDirectory(target);
                    ContentDefinitionSerializer.Serialize(
                        Path.Combine(target, "pack.xml"),
                        new ContentPackDefinition
                        {
                            ID = "target",
                            Version = "1.0.0",
                            DisplayName = "Target",
                            BasePackID = pack.Definition.ID,
                        }
                    );
                    var selection = new UserContentSettings();
                    selection.SetActivePack(pack.Definition.ID, pack.Definition.Version, null);
                    selection.SetModLoadOrder(
                        "target",
                        new[] { "historical-mod" },
                        new[] { "1.0.0" },
                        "1.0.0"
                    );
                    selection.SetPackVersion("target", "");
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );
                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);
                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.GetPackVersion("target"), Is.EqualTo(""));
                    Assert.That(saved.GetModLoadOrder("target", "1.0.0"), Is.Empty);
                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        "target",
                        null,
                        Array.Empty<InstalledModContent>(),
                        true,
                        packVersion: "1.0.0"
                    );
                    Assert.That(
                        UserSettingsManager.ReadContentSelection().GetModLoadOrder("target"),
                        Is.Empty
                    );
                }
            );
        }

        [TestCase("pinned")]
        [TestCase("blank")]
        [TestCase("partial")]
        [TestCase("omitted")]
        [TestCase("missing-unpinned")]
        [TestCase("empty")]
        [TestCase("partial-known")]
        [TestCase("stale-global-disabled")]
        public void ReadModLoadOrder_SavedVersions_PreservesMembership(string scenario)
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "first", "first", "1.0.0");
                    WriteSelectionMod(pack, "second", "second", "1.0.0");
                    if (scenario == "partial-known")
                        WriteSelectionMod(pack, "newer-first", "first", "2.0.0");
                    var selection = new UserContentSettings();
                    if (scenario == "stale-global-disabled")
                        selection.DisabledModIDs = new[] { "first", "second" };
                    selection.SetActivePack(pack.Definition.ID, pack.Definition.Version, null);
                    string[] ids =
                        scenario == "missing-unpinned"
                            ? new[] { "first", "missing", "second" }
                            : new[] { "first", "second" };
                    string[] versions =
                        scenario is "partial" or "partial-known" ? new[] { "1.0.0" }
                        : scenario == "empty" ? Array.Empty<string>()
                        : scenario == "blank" ? new[] { "1.0.0", "" }
                        : new[] { "1.0.0", "1.0.0" };
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        ids,
                        versions,
                        pack.Definition.Version
                    );
                    string json = JsonUtility.ToJson(new UserSettingsModel { Content = selection });
                    if (scenario is "omitted" or "missing-unpinned")
                        json = Regex.Replace(json, @",?""ModVersions"":\[[^\]]*\]", "");
                    File.WriteAllText(path, json);
                    if (scenario == "missing-unpinned")
                    {
                        Assert.That(
                            () =>
                                UserSettingsManager.ReadModLoadOrder(
                                    pack.ContentRootPath,
                                    pack.Definition.ID,
                                    pack.Definition.Version
                                ),
                            Throws.TypeOf<ContentModNotFoundException>()
                        );
                        Assert.That(File.ReadAllText(path), Is.EqualTo(json));
                        return;
                    }
                    var original = UserSettingsManager.ReadModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version
                    );
                    UserSettingsManager.UpdateModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version,
                        original,
                        original.Select(mod => mod.ID).Reverse().ToArray()
                    );
                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.GetModLoadOrder(pack.Definition.ID), Is.EquivalentTo(ids));
                    Assert.That(saved.GetModVersions(pack.Definition.ID), Is.All.EqualTo("1.0.0"));
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UpdateModLoadOrder_MissingRememberedMod_PreservesSettings(bool pinned)
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "first", "first", "1.0.0");
                    var selection = new UserContentSettings();
                    selection.SetActivePack(pack.Definition.ID, pack.Definition.Version, null);
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "first", "missing" },
                        new[] { "1.0.0", "1.0.0" },
                        pack.Definition.Version
                    );
                    string before = JsonUtility.ToJson(
                        new UserSettingsModel { Content = selection }
                    );
                    if (!pinned)
                        before = Regex.Replace(before, @",?""ModVersions"":\[[^\]]*\]", "");
                    File.WriteAllText(path, before);
                    Assert.That(
                        () =>
                            UserSettingsManager.UpdateModLoadOrder(
                                pack.ContentRootPath,
                                pack.Definition.ID,
                                pack.Definition.Version,
                                new[]
                                {
                                    ContentFileResolver.ReadValidatedMod(
                                        Path.Combine(
                                            ContentFileResolver.ResolveModsRootPath(
                                                pack.ContentRootPath
                                            ),
                                            "first"
                                        )
                                    ),
                                },
                                new[] { "first" }
                            ),
                        Throws.TypeOf<ContentModNotFoundException>()
                    );
                    Assert.That(File.ReadAllText(path), Is.EqualTo(before));
                }
            );
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void UpdateContentSelection_SwitchingCopies_RestartsWithAvailableCampaign(
            bool startWithProject,
            bool sharedCampaign
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var first = WriteCampaignCopy(pack, "example", startWithProject, true);
                    var replacement = WriteCampaignCopy(
                        pack,
                        "example",
                        !startWithProject,
                        sharedCampaign
                    );
                    var other = WriteSelectionMod(pack, "other", "other", "1.0.0");
                    SelectCampaign(path, pack, first, other);

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { replacement },
                        true
                    );

                    var loaded = TestPackFixture.RestartWithSelection(pack);
                    Assert.That(
                        loaded.Scenario.ID,
                        Is.EqualTo(sharedCampaign ? "custom" : pack.Scenario.ID)
                    );
                    Assert.That(
                        loaded.FileResolver.Mods.Select(mod => mod.ID),
                        Is.EquivalentTo(new[] { "example", "other" })
                    );
                    Assert.That(
                        loaded.FileResolver.Mods.Single(mod => mod.ID == "example").ProjectFolder,
                        Is.EqualTo(replacement.ProjectFolder)
                    );
                }
            );
        }

        [Test]
        public void UpdateModLoadOrder_OverrideReplacesSelectedCampaign_RestartsWithBothMods()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var lower = WriteSelectionMod(pack, "lower", "lower", "1.0.0");
                    var upper = WriteCampaignCopy(pack, "upper", true, true);
                    string relative = "Content/Pack/Scenarios/custom/scenario.xml";
                    string mods = ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath);
                    var alternate =
                        ContentDefinitionSerializer.Deserialize<ContentScenarioDefinition>(
                            Path.Combine(upper.ProjectRoot, relative)
                        );
                    alternate.ID = "alternate";
                    ContentDefinitionSerializer.Serialize(
                        Path.Combine(mods, "lower", relative),
                        alternate
                    );
                    SelectCampaign(path, pack, lower, upper);
                    var original = UserSettingsManager.ReadModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version
                    );

                    UserSettingsManager.UpdateModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version,
                        original,
                        new[] { "upper", "lower" }
                    );

                    var loaded = TestPackFixture.RestartWithSelection(pack);
                    Assert.That(loaded.Scenario.ID, Is.EqualTo(pack.Scenario.ID));
                    Assert.That(
                        loaded.FileResolver.Mods.Select(mod => mod.ID),
                        Is.EqualTo(new[] { "upper", "lower" })
                    );
                }
            );
        }

        [Test]
        public void UpdateContentSelection_DisabledCampaign_SelectsRemainingDefault()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var mod = WriteSelectionMod(pack, "campaign", "campaign", "1.0.0");
                    var selection = new UserContentSettings();
                    selection.SetActivePack(pack.Definition.ID, pack.Definition.Version, "custom");
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { mod.ID },
                        new[] { mod.Version },
                        pack.Definition.Version
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { mod },
                        false
                    );

                    Assert.That(
                        UserSettingsManager.ReadContentSelection().ActiveScenarioID,
                        Is.EqualTo(pack.Scenario.ID)
                    );
                }
            );
        }

        [TestCase("1.0.0", false, true)]
        [TestCase("2.0.0", false, false)]
        [TestCase(null, false, true)]
        [TestCase("", false, true)]
        [TestCase("1.0.0", true, true)]
        [TestCase("2.0.0", true, false)]
        public void UpdateContentSelection_RemovedModWithUnavailableContent_PreservesOtherSelections(
            string selectedVersion,
            bool partialVersions,
            bool removed
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var selection = new UserContentSettings
                    {
                        DisabledModIDs = new[] { "unrelated" },
                    };
                    selection.SetActivePack("active-pack", "4.0.0", "saved-scenario");
                    selection.SetModLoadOrder(
                        "unavailable-base",
                        new[] { "example", "unavailable-mod" },
                        selectedVersion == null ? null
                            : partialVersions ? new[] { selectedVersion }
                            : new[] { selectedVersion, "3.0.0" },
                        "1.0.0"
                    );
                    selection.SetModLoadOrder(
                        "unavailable-base",
                        new[] { "example" },
                        new[] { "5.0.0" },
                        "2.0.0"
                    );
                    selection.SetModLoadOrder(
                        "other-pack",
                        new[] { "other-mod" },
                        new[] { "6.0.0" },
                        "1.0.0"
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        Path.Combine(pack.ContentRootPath, "not-installed"),
                        null,
                        null,
                        Array.Empty<InstalledModContent>(),
                        false,
                        removedMods: new[]
                        {
                            new InstalledModContent
                            {
                                ID = "example",
                                Version = "1.0.0",
                                BasePackID = "unavailable-base",
                                BasePackVersion = "1.0.0",
                            },
                        }
                    );

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetModLoadOrder("unavailable-base", "1.0.0"),
                        Is.EqualTo(
                            removed
                                ? new[] { "unavailable-mod" }
                                : new[] { "example", "unavailable-mod" }
                        )
                    );
                    string[] expectedVersions =
                        removed
                            ? new[]
                            {
                                partialVersions || selectedVersion == null ? string.Empty : "3.0.0",
                            }
                        : partialVersions ? new[] { selectedVersion }
                        : new[] { selectedVersion, "3.0.0" };
                    Assert.That(
                        saved.GetModVersions("unavailable-base", "1.0.0"),
                        Is.EqualTo(expectedVersions)
                    );
                    Assert.That(
                        saved.GetModLoadOrder("unavailable-base", "2.0.0"),
                        Is.EqualTo(new[] { "example" })
                    );
                    Assert.That(
                        saved.GetModVersions("unavailable-base", "2.0.0"),
                        Is.EqualTo(new[] { "5.0.0" })
                    );
                    Assert.That(
                        saved.GetModLoadOrder("other-pack", "1.0.0"),
                        Is.EqualTo(new[] { "other-mod" })
                    );
                    Assert.That(
                        saved.GetModVersions("other-pack", "1.0.0"),
                        Is.EqualTo(new[] { "6.0.0" })
                    );
                    Assert.That(
                        saved.DisabledModIDs,
                        Is.EquivalentTo(
                            removed ? new[] { "unrelated", "example" } : new[] { "unrelated" }
                        )
                    );
                    Assert.That(saved.ActivePackID, Is.EqualTo("active-pack"));
                    Assert.That(saved.ActivePackVersion, Is.EqualTo("4.0.0"));
                    Assert.That(saved.ActiveScenarioID, Is.EqualTo("saved-scenario"));
                }
            );
        }

        [Test]
        public void UpdateContentSelection_RemovedModWithLegacyPreferences_PreservesImplicitSelections()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var selection = new UserContentSettings
                    {
                        DisabledModIDs = new[] { "unrelated" },
                    };
                    selection.SetActivePack("active-pack", "4.0.0", "saved-scenario");
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        Path.Combine(pack.ContentRootPath, "not-installed"),
                        null,
                        null,
                        Array.Empty<InstalledModContent>(),
                        false,
                        removedMods: new[]
                        {
                            new InstalledModContent
                            {
                                ID = "example",
                                Version = "1.0.0",
                                BasePackID = "unavailable-base",
                                BasePackVersion = "1.0.0",
                            },
                        }
                    );

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.DisabledModIDs,
                        Is.EquivalentTo(new[] { "example", "unrelated" })
                    );
                    Assert.That(saved.HasModLoadOrderPreferences, Is.False);
                    Assert.That(saved.GetModLoadOrder("unavailable-base"), Is.Null);
                    Assert.That(saved.ActivePackID, Is.EqualTo("active-pack"));
                    Assert.That(saved.ActivePackVersion, Is.EqualTo("4.0.0"));
                    Assert.That(saved.ActiveScenarioID, Is.EqualTo("saved-scenario"));
                }
            );
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void CreateModRemovalCheck_RequiredWorkingCopy_ProtectsOnlyAppliedFolder(
            bool useProject,
            bool missingSibling
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string root = pack.ContentRootPath;
                    string mods = ContentFileResolver.ResolveModsRootPath(root);
                    string project = Path.Combine(
                        ContentFileResolver.ResolveProjectsRootPath(root),
                        "draft"
                    );
                    WriteSelectionMod(pack, "required", "required", "1.0.0");
                    Directory.CreateDirectory(project);
                    File.Copy(
                        Path.Combine(mods, "required", "mod.xml"),
                        Path.Combine(project, "mod.xml")
                    );
                    WriteSelectionMod(pack, "dependent", "dependent", "1.0.0");
                    string manifest = Path.Combine(mods, "dependent", "mod.xml");
                    File.WriteAllText(
                        manifest,
                        File.ReadAllText(manifest)
                            .Replace(
                                "</ContentModDefinition>",
                                "<Requires><Mod><ID>required</ID><Version>1.0.0</Version></Mod></Requires></ContentModDefinition>"
                            )
                    );
                    var selection = new UserContentSettings();
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        missingSibling
                            ? new[] { "required", "missing", "dependent" }
                            : new[] { "required", "dependent" },
                        Enumerable.Repeat("1.0.0", missingSibling ? 3 : 2),
                        pack.Definition.Version,
                        modProjectFolders: new[] { useProject ? "draft" : "" }.Concat(
                            Enumerable.Repeat("", missingSibling ? 2 : 1)
                        )
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );
                    var store = new ModPackageStore(root, new ThunderstoreClient());
                    var validate = UserSettingsManager.CreateModRemovalCheck(root);
                    TestDelegate remove = () =>
                        store.ValidateLocalProjectRemoval(project, Array.Empty<string>(), validate);
                    if (useProject)
                        Assert.Throws<ModPackageStore.DependencyConflict>(remove);
                    else
                        Assert.DoesNotThrow(remove);
                }
            );
        }

        [Test]
        public void UpdateContentSelection_DisablingRequiredMod_RejectsWithoutChangingSettings()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var required = WriteSelectionMod(pack, "required", "required", "1.0.0");
                    WriteSelectionMod(pack, "dependent", "dependent", "1.0.0");
                    string definition = Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                        "dependent",
                        "mod.xml"
                    );
                    File.WriteAllText(
                        definition,
                        File.ReadAllText(definition)
                            .Replace(
                                "</ContentModDefinition>",
                                "<Requires><Mod><ID>required</ID><Version>1.0.0</Version></Mod></Requires></ContentModDefinition>"
                            )
                    );
                    var selection = new UserContentSettings();
                    selection.SetActivePack(pack.Definition.ID, pack.Definition.Version, null);
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "required", "dependent" },
                        new[] { "1.0.0", "1.0.0" },
                        pack.Definition.Version
                    );
                    string before = JsonUtility.ToJson(
                        new UserSettingsModel { Content = selection }
                    );
                    File.WriteAllText(path, before);

                    Assert.That(
                        () =>
                            UserSettingsManager.UpdateContentSelection(
                                pack.ContentRootPath,
                                null,
                                null,
                                new[] { required },
                                false
                            ),
                        Throws.InvalidOperationException
                    );

                    Assert.That(File.ReadAllText(path), Is.EqualTo(before));
                }
            );
        }

        [Test]
        public void UpdateContentSelection_RemovedPackAndMod_SelectsFallbackAndClearsMembership()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var selection = new UserContentSettings();
                    selection.SetActivePack("removed-pack", "1.0.0", "removed-scenario");
                    selection.SetModLoadOrder(
                        "removed-pack",
                        new[] { "removed-mod" },
                        new[] { "1.0.0" },
                        "1.0.0"
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        Array.Empty<InstalledModContent>(),
                        false,
                        removedPacks: new[]
                        {
                            new InstalledModContent
                            {
                                ID = "removed-pack",
                                Version = "1.0.0",
                                IsPack = true,
                            },
                        },
                        removedMods: new[]
                        {
                            new InstalledModContent
                            {
                                ID = "removed-mod",
                                Version = "1.0.0",
                                BasePackID = "removed-pack",
                                BasePackVersion = "1.0.0",
                            },
                        }
                    );

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.ActivePackID, Is.EqualTo(pack.Definition.ID));
                    Assert.That(saved.ActivePackVersion, Is.EqualTo(pack.Definition.Version));
                    Assert.That(saved.ActiveScenarioID, Is.Empty);
                    Assert.That(saved.GetModLoadOrder("removed-pack", "1.0.0"), Is.Empty);
                }
            );
        }

        [Test]
        public void Save_ConcurrentPackVersionSelections_PreservesBothRememberedReleases()
        {
            WithSettingsFile(path =>
            {
                var first = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var second = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                first.Load();
                second.Load();
                first.Settings.Content.SetActivePack("first", "1.0.7", null);
                first.Settings.Content.SetActivePack("second", "2.0.0", null);
                second.Settings.Content.SetActivePack("third", "3.0.0", null);
                first.Save();
                second.Save();
                var saved = new UserSettingsManager(null, CreateDisplayManager(), null, path)
                    .Load()
                    .Content;
                Assert.That(saved.GetPackVersion("first"), Is.EqualTo("1.0.7"));
                Assert.That(saved.GetPackVersion("second"), Is.EqualTo("2.0.0"));
                Assert.That(saved.GetPackVersion("third"), Is.EqualTo("3.0.0"));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UpdateModLoadOrder_PackReleaseChanged_RejectsStaleOrderWithoutChangingSettings(
            bool active
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "first", "first", "1.0.0");
                    WriteSelectionMod(pack, "second", "second", "1.0.0");
                    var settings = new global::UserSettings();
                    settings.Content.SetActivePack(
                        pack.Definition.ID,
                        pack.Definition.Version,
                        null
                    );
                    settings.Content.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "first", "second" },
                        new[] { "1.0.0", "1.0.0" },
                        pack.Definition.Version
                    );
                    File.WriteAllText(path, JsonUtility.ToJson(settings));
                    var original = UserSettingsManager.ReadModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version
                    );
                    settings.Content.SetPackVersion(pack.Definition.ID, "2.0.0");
                    if (!active)
                        settings.Content.SetActivePack("other", "1.0.0", null);
                    File.WriteAllText(path, JsonUtility.ToJson(settings));
                    string before = File.ReadAllText(path);
                    Assert.That(
                        () =>
                            UserSettingsManager.UpdateModLoadOrder(
                                pack.ContentRootPath,
                                pack.Definition.ID,
                                pack.Definition.Version,
                                original,
                                new[] { "second", "first" }
                            ),
                        Throws.InvalidOperationException.With.Message.Contains("version changed")
                    );
                    Assert.That(File.ReadAllText(path), Is.EqualTo(before));
                }
            );
        }

        [Test]
        public void UpdateModLoadOrder_UnchangedPackRelease_AppliesRequestedOrder()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    File.WriteAllText(path, JsonUtility.ToJson(new global::UserSettings()));
                    WriteSelectionMod(pack, "first", "first", "1.0.0");
                    WriteSelectionMod(pack, "second", "second", "1.0.0");
                    var original = UserSettingsManager.ReadModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version
                    );
                    UserSettingsManager.UpdateModLoadOrder(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Definition.Version,
                        original,
                        new[] { "second", "first" }
                    );
                    Assert.That(
                        UserSettingsManager
                            .ReadContentSelection()
                            .GetModLoadOrder(pack.Definition.ID, pack.Definition.Version),
                        Is.EqualTo(new[] { "second", "first" })
                    );
                }
            );
        }

        [Test]
        public void UpdateModLoadOrder_ReorderingEnabledMods_KeepsDisabledModsInTheirSlots()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string packID = pack.Definition.ID;
                    string version = pack.Definition.Version;
                    WriteSelectionMod(pack, "first", "first", "1.0.0");
                    WriteSelectionMod(pack, "second", "second", "2.0.0");
                    WriteSelectionMod(pack, "disabled", "disabled", "1.0.0");
                    var selection = new UserContentSettings();
                    selection.SetModLoadOrder(
                        packID,
                        new[] { "first", "second" },
                        new[] { "1.0.0", "2.0.0" },
                        version,
                        new[] { "first", "disabled", "second" }
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );
                    var original = UserSettingsManager.ReadModLoadOrder(
                        pack.ContentRootPath,
                        packID,
                        version
                    );

                    UserSettingsManager.UpdateModLoadOrder(
                        pack.ContentRootPath,
                        packID,
                        version,
                        original,
                        new[] { "second", "first" }
                    );

                    Assert.That(
                        UserSettingsManager
                            .ReadContentSelection()
                            .GetPreferredModOrder(packID, version),
                        Is.EqualTo(new[] { "second", "disabled", "first" })
                    );
                }
            );
        }

        [Test]
        public void UpdateContentSelection_UniversalMod_ChangesOnlyTheActivePack()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string id = pack.Definition.ID;
                    string version = pack.Definition.Version;
                    var visual = WriteSelectionMod(pack, "local", "local", "1.0.0");
                    visual.BasePackID = null;
                    visual.BasePackVersion = null;
                    File.WriteAllText(
                        Path.Combine(
                            ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                            "local",
                            "mod.xml"
                        ),
                        "<ContentModDefinition><ID>local</ID><DisplayName>Local</DisplayName>"
                            + "<Version>1.0.0</Version><ClientOnly>true</ClientOnly></ContentModDefinition>"
                    );
                    var selection = new UserContentSettings();
                    selection.SetActivePack(id, version, pack.Scenario.ID);
                    foreach (var target in new[] { id, "other" })
                        selection.SetModLoadOrder(
                            target,
                            new[] { "local" },
                            new[] { "1.0.0" },
                            version
                        );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { visual },
                        false
                    );
                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.GetModLoadOrder(id, version), Is.Empty);
                    Assert.That(
                        saved.GetModLoadOrder("other", version),
                        Is.EqualTo(new[] { "local" })
                    );
                    Assert.That(saved.DisabledModIDs, Does.Not.Contain("local"));
                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        Array.Empty<InstalledModContent>(),
                        false,
                        removedMods: new[] { visual }
                    );
                    saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.GetModLoadOrder("other", version), Is.Empty);
                    Assert.That(saved.DisabledModIDs, Does.Not.Contain("local"));

                    // A previous pack-specific release of the same mod was disabled.
                    saved.DisabledModIDs = new[] { "local" };
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = saved })
                    );
                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { visual },
                        true
                    );
                    saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.GetModLoadOrder(id, version), Is.EqualTo(new[] { "local" }));
                    Assert.That(saved.GetModLoadOrder("other", version), Is.Empty);
                    Assert.That(saved.DisabledModIDs, Does.Not.Contain("local"));
                }
            );
        }

        [Test]
        public void UpdateContentSelection_EnablingAModAtASavedPosition_LoadsTheRequestedReleaseInThatPosition()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string packID = pack.Definition.ID;
                    string version = pack.Definition.Version;
                    var first = WriteSelectionMod(pack, "older-first", "first", "1.0.0");
                    WriteSelectionMod(pack, "newer-first", "first", "2.0.0");
                    WriteSelectionMod(pack, "second", "second", "3.0.0");
                    var selection = new UserContentSettings();
                    selection.SetModLoadOrder(
                        packID,
                        new[] { "second" },
                        new[] { "3.0.0" },
                        version,
                        new[] { "first", "second" }
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { first },
                        true
                    );

                    var active = UserSettingsManager.ReadModLoadOrder(
                        pack.ContentRootPath,
                        packID,
                        version
                    );
                    Assert.That(
                        active.Select(mod => (mod.ID, mod.Version)),
                        Is.EqualTo(new[] { ("first", "1.0.0"), ("second", "3.0.0") })
                    );
                }
            );
        }

        [Test]
        public void UpdateContentSelection_DisablingFromAnAppliedOrder_RetainsTheModsPriority()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string packID = pack.Definition.ID;
                    string version = pack.Definition.Version;
                    var first = WriteSelectionMod(pack, "first", "first", "1.0.0");
                    WriteSelectionMod(pack, "second", "second", "1.0.0");
                    var selection = new UserContentSettings();
                    selection.SetModLoadOrder(
                        packID,
                        new[] { "first", "second" },
                        new[] { "1.0.0", "1.0.0" },
                        version
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { first },
                        false
                    );

                    Assert.That(
                        UserSettingsManager
                            .ReadContentSelection()
                            .GetPreferredModOrder(packID, version),
                        Is.EqualTo(new[] { "first", "second" })
                    );
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PreserveContentSelection_LegacySettings_MigratesInactivePacksToo(bool update)
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var active = WriteSelectionMod(pack, "active", "active", "1.0.0");
                    string other = Path.Combine(pack.ContentRootPath, "Packs", "other");
                    Directory.CreateDirectory(other);
                    ContentDefinitionSerializer.Serialize(
                        Path.Combine(other, "pack.xml"),
                        new ContentPackDefinition
                        {
                            ID = "other-pack",
                            Version = "1.0.0",
                            DisplayName = "Other",
                        }
                    );
                    WriteSelectionMod(pack, "inactive", "inactive", "1.0.0", "other-pack");
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(
                            new UserSettingsModel
                            {
                                Content = new UserContentSettings
                                {
                                    ActivePackID = pack.Definition.ID,
                                },
                            }
                        )
                    );

                    if (update)
                        UserSettingsManager.UpdateContentSelection(
                            pack.ContentRootPath,
                            null,
                            null,
                            new[] { active },
                            true
                        );
                    else
                        UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetModLoadOrder("other-pack"),
                        Is.EqualTo(new[] { "inactive" })
                    );
                    Assert.That(saved.GetModVersions("other-pack"), Is.EqualTo(new[] { "1.0.0" }));
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(new[] { "active" })
                    );
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UpdateContentSelection_LegacyPackIsRetained_PreservesItsExistingMods(
            bool anotherPack
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "existing", "existing", "1.0.0");
                    var enabled = WriteSelectionMod(pack, "enabled", "enabled", "1.0.0");
                    string retained = Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                        ".versions",
                        "old-pack"
                    );
                    Directory.CreateDirectory(Path.GetDirectoryName(retained));
                    Directory.Move(pack.PackRootPath, retained);
                    if (anotherPack)
                    {
                        string other = Path.Combine(pack.ContentRootPath, "Packs", "other");
                        Directory.CreateDirectory(other);
                        ContentDefinitionSerializer.Serialize(
                            Path.Combine(other, "pack.xml"),
                            new ContentPackDefinition
                            {
                                ID = "other",
                                Version = "1.0.0",
                                DisplayName = "Other",
                            }
                        );
                    }
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(
                            new UserSettingsModel
                            {
                                Content = new UserContentSettings
                                {
                                    ActivePackID = pack.Definition.ID,
                                    ActivePackVersion = pack.Definition.Version,
                                },
                            }
                        )
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { enabled },
                        true
                    );

                    Assert.That(
                        UserSettingsManager
                            .ReadContentSelection()
                            .GetModLoadOrder(pack.Definition.ID),
                        Is.EquivalentTo(new[] { "existing", "enabled" })
                    );
                }
            );
        }

        [Test]
        public void UpdateContentSelection_LegacyBasePackMissing_ReportsTheRequiredPack()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var mod = WriteSelectionMod(pack, "example", "example", "1.0.0");
                    Directory.Delete(pack.PackRootPath, true);
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(
                            new UserSettingsModel
                            {
                                Content = new UserContentSettings
                                {
                                    ActivePackID = pack.Definition.ID,
                                },
                            }
                        )
                    );

                    var error = Assert.Throws<ContentPackNotFoundException>(() =>
                        UserSettingsManager.UpdateContentSelection(
                            pack.ContentRootPath,
                            null,
                            null,
                            new[] { mod },
                            true
                        )
                    );

                    Assert.That(error.PackID, Is.EqualTo(pack.Definition.ID));
                    Assert.That(
                        UserSettingsManager.ReadContentSelection().HasModLoadOrderPreferences,
                        Is.False
                    );
                }
            );
        }

        [Test]
        public void PreserveContentSelection_NoSettings_KeepsExistingModsDisabled()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "existing", "existing", "1.0.0");
                    File.Delete(path);

                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.HasModLoadOrderPreferences, Is.True);
                    Assert.That(saved.GetModLoadOrder(pack.Definition.ID), Is.Empty);
                }
            );
        }

        [Test]
        public void PreserveContentSelection_ExplicitOrderOverridesGlobalDisabledFlags_PreservesMembership()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "example", "example", "1.0.0");
                    var selection = new UserContentSettings
                    {
                        ActivePackID = pack.Definition.ID,
                        DisabledModIDs = new[] { "example" },
                    };
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "example" },
                        packVersion: pack.Definition.Version
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(new[] { "example" })
                    );
                    Assert.That(
                        saved.GetModVersions(pack.Definition.ID),
                        Is.EqualTo(new[] { "1.0.0" })
                    );
                }
            );
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("1.0.0")]
        public void PreserveContentSelection_RememberedModMissing_LeavesItsUnresolvedPreference(
            string version
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var selection = new UserContentSettings { ActivePackID = pack.Definition.ID };
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "missing" },
                        version == null ? null : new[] { version }
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    var before = UserSettingsManager
                        .ReadContentSelection()
                        .GetModVersions(pack.Definition.ID);
                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetPackVersion(pack.Definition.ID),
                        Is.EqualTo(pack.Definition.Version)
                    );
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(new[] { "missing" })
                    );
                    Assert.That(saved.GetModVersions(pack.Definition.ID), Is.EqualTo(before));
                    string newer = Path.Combine(pack.ContentRootPath, "Packs", "newer");
                    Directory.CreateDirectory(newer);
                    ContentDefinitionSerializer.Serialize(
                        Path.Combine(newer, "pack.xml"),
                        new ContentPackDefinition
                        {
                            ID = pack.Definition.ID,
                            Version = "2.0.0",
                            DisplayName = "Newer release",
                        }
                    );
                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);
                    saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetPackVersion(pack.Definition.ID),
                        Is.EqualTo(pack.Definition.Version)
                    );
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(new[] { "missing" })
                    );
                }
            );
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void PreserveContentSelection_IncompleteModVersions_PinsTheExistingStack(
            bool hasOrder,
            bool blankVersions
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "original", "example", "1.0.0");
                    var selection = new UserContentSettings
                    {
                        ActivePackID = pack.Definition.ID,
                        ActivePackVersion = pack.Definition.Version,
                    };
                    if (hasOrder)
                        selection.SetModLoadOrder(
                            pack.Definition.ID,
                            new[] { "example" },
                            blankVersions ? new[] { "" } : null,
                            pack.Definition.Version
                        );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);
                    WriteSelectionMod(pack, "newer", "example", "2.0.0");

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(new[] { "example" })
                    );
                    Assert.That(
                        saved.GetModVersions(pack.Definition.ID),
                        Is.EqualTo(new[] { "1.0.0" })
                    );
                    Assert.That(
                        ContentPackLoader
                            .DiscoverModResolver(
                                pack.ContentRootPath,
                                pack.Definition.ID,
                                saved.DisabledModIDs,
                                saved.GetModLoadOrder(pack.Definition.ID),
                                saved.GetModLoadOrder(pack.Definition.ID),
                                saved.GetModVersions(pack.Definition.ID),
                                saved.GetPackVersion(pack.Definition.ID)
                            )
                            .Mods.Single()
                            .Version,
                        Is.EqualTo("1.0.0")
                    );
                }
            );
        }

        [Test]
        public void PreserveContentSelection_ModVersionsAlreadyKnown_AlsoRecordsTheUnversionedPack()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    WriteSelectionMod(pack, "original", "example", "1.0.0");
                    var selection = new UserContentSettings { ActivePackID = pack.Definition.ID };
                    selection.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "example" },
                        new[] { "1.0.0" }
                    );
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.ActivePackVersion, Is.EqualTo(pack.Definition.Version));
                    Assert.That(
                        saved.ModLoadOrders.Single().PackVersion,
                        Is.EqualTo(pack.Definition.Version)
                    );
                    Assert.That(
                        saved.GetModVersions(pack.Definition.ID),
                        Is.EqualTo(new[] { "1.0.0" })
                    );
                }
            );
        }

        [Test]
        public void PreserveContentSelection_MissingParent_LeavesTheUnresolvedPreferencesAvailableForRepair()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    string child = Path.Combine(pack.ContentRootPath, "Packs", "child");
                    Directory.CreateDirectory(child);
                    ContentDefinitionSerializer.Serialize(
                        Path.Combine(child, "pack.xml"),
                        new ContentPackDefinition
                        {
                            ID = "child",
                            DisplayName = "Child",
                            Version = "1.0.0",
                            BasePackID = "missing-parent",
                        }
                    );
                    var selection = new UserContentSettings
                    {
                        ActivePackID = "child",
                        ActiveScenarioID = "saved-scenario",
                        DisabledModIDs = new[] { "disabled" },
                    };
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.PreserveContentSelection(pack.ContentRootPath);

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.ActivePackID, Is.EqualTo("child"));
                    Assert.That(saved.ActiveScenarioID, Is.EqualTo("saved-scenario"));
                    Assert.That(saved.ActivePackVersion, Is.Empty);
                    Assert.That(saved.HasModLoadOrderPreferences, Is.False);
                    Assert.That(saved.ModLoadOrders, Is.Empty);
                    Assert.That(saved.DisabledModIDs, Is.EqualTo(new[] { "disabled" }));
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UpdateContentSelection_LegacyPreferences_PersistsTheChosenModRelease(
            bool rememberedPack
        )
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var older = WriteSelectionMod(pack, "older", "example", "1.0.0");
                    WriteSelectionMod(pack, "newer", "example", "2.0.0");
                    WriteSelectionMod(pack, "other", "other", "1.0.0");
                    var selection = new UserContentSettings
                    {
                        ActivePackID = pack.Definition.ID,
                        ActivePackVersion = rememberedPack ? pack.Definition.Version : "",
                    };
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = selection })
                    );

                    UserSettingsManager.UpdateContentSelection(
                        pack.ContentRootPath,
                        null,
                        null,
                        new[] { older },
                        true
                    );

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(saved.HasModLoadOrderPreferences, Is.True);
                    var order = saved.GetModLoadOrder(pack.Definition.ID);
                    var versions = saved.GetModVersions(pack.Definition.ID);
                    Assert.That(order, Does.Contain("other"));
                    Assert.That(versions[order.ToList().IndexOf("example")], Is.EqualTo("1.0.0"));
                }
            );
        }

        [TestCase("{broken")]
        [TestCase("")]
        [TestCase("null")]
        public void TryReadContentSelection_InvalidSettings_ReportsTheErrorWithoutChangingTheFile(
            string invalid
        )
        {
            string path = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            string previous = File.Exists(path) ? File.ReadAllText(path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                File.WriteAllText(path, invalid);

                bool success = UserSettingsManager.TryReadContentSelection(
                    out var selection,
                    out Exception error
                );

                Assert.That(success, Is.False);
                Assert.That(selection, Is.Null);
                Assert.That(error, Is.Not.Null);
                Assert.That(File.ReadAllText(path), Is.EqualTo(invalid));
            }
            finally
            {
                if (previous == null)
                    File.Delete(path);
                else
                    File.WriteAllText(path, previous);
            }
        }

        [Test]
        public void TryReadContentSelection_NoSettings_ReturnsDefaultsWithoutAnError()
        {
            string path = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            string previous = File.Exists(path) ? File.ReadAllText(path) : null;
            try
            {
                File.Delete(path);

                bool success = UserSettingsManager.TryReadContentSelection(
                    out var selection,
                    out Exception error
                );

                Assert.That(success, Is.True);
                Assert.That(selection, Is.Not.Null);
                Assert.That(error, Is.Null);
            }
            finally
            {
                if (previous != null)
                    File.WriteAllText(path, previous);
            }
        }

        [TestCase("1.0.0", "old-only", false)]
        [TestCase("2.0.0", "", false)]
        [TestCase("1.0.0", "old-only", true)]
        [TestCase("2.0.0", "", true)]
        public void UpdateContentSelection_AddOnTargetsPackRelease_PreservesOnlyThatReleasesScenario(
            string version,
            string expectedScenario,
            bool legacyVersion
        )
        {
            string settings = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            string previous = File.Exists(settings) ? File.ReadAllText(settings) : null;
            string directory = Path.Combine(
                Path.GetTempPath(),
                "settings-release-" + Guid.NewGuid().ToString("N")
            );
            try
            {
                string root = Path.Combine(directory, "Content");
                ContentPack pack = TestPackFixture.Install(root);
                string original = pack.FileResolver.PackRootPath;
                string newer = Path.Combine(root, "Packs", "newer");
                foreach (
                    string file in Directory.EnumerateFiles(
                        original,
                        "*",
                        SearchOption.AllDirectories
                    )
                )
                {
                    string target = Path.Combine(newer, Path.GetRelativePath(original, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target);
                }
                string manifest = Path.Combine(newer, "pack.xml");
                var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    manifest
                );
                definition.Version = "2.0.0";
                ContentDefinitionSerializer.Serialize(manifest, definition);
                string oldScenario = Path.Combine(
                    original,
                    "Scenarios",
                    "Standard",
                    "old-scenario.xml"
                );
                var scenario = ContentDefinitionSerializer.Deserialize<ContentScenarioDefinition>(
                    Path.Combine(original, "Scenarios", "Standard", "scenario.xml")
                );
                scenario.ID = "old-only";
                ContentDefinitionSerializer.Serialize(oldScenario, scenario);
                pack.Definition.ScenarioPaths.Add("Scenarios/Standard/old-scenario.xml");
                ContentDefinitionSerializer.Serialize(
                    Path.Combine(original, "pack.xml"),
                    pack.Definition
                );
                var preferences = new UserContentSettings
                {
                    ActivePackID = pack.Definition.ID,
                    ActivePackVersion = legacyVersion ? "" : "1.0.0",
                    ActiveScenarioID = "old-only",
                    HasModLoadOrderPreferences = true,
                };
                preferences.SetModLoadOrder(
                    pack.Definition.ID,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "1.0.0"
                );
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllText(
                    settings,
                    JsonUtility.ToJson(new UserSettingsModel { Content = preferences })
                );
                string modRoot = Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(root),
                    "example"
                );
                Directory.CreateDirectory(modRoot);
                File.WriteAllText(
                    Path.Combine(modRoot, "mod.xml"),
                    "<ContentModDefinition><ID>example</ID><DisplayName>Example</DisplayName><Version>1.0.0</Version>"
                        + "<BasePackID>"
                        + pack.Definition.ID
                        + "</BasePackID><BasePackVersion>"
                        + version
                        + "</BasePackVersion></ContentModDefinition>"
                );

                UserSettingsManager.UpdateContentSelection(
                    root,
                    null,
                    null,
                    new[]
                    {
                        new InstalledModContent
                        {
                            ID = "example",
                            Version = "1.0.0",
                            BasePackID = pack.Definition.ID,
                            BasePackVersion = version,
                        },
                    },
                    true
                );

                var saved = UserSettingsManager.ReadContentSelection();
                Assert.That(saved.ActiveScenarioID, Is.EqualTo(expectedScenario));
                var recoveries = new List<string>();
                var loaded = ContentPackLoader.OpenActive(
                    root,
                    saved.ActivePackID,
                    saved.ActiveScenarioID,
                    saved.DisabledModIDs,
                    saved.GetModLoadOrder,
                    recoveries.Add,
                    saved.GetModVersions,
                    saved.GetPackVersion
                );
                Assert.That(recoveries, Is.Empty);
                Assert.That(
                    loaded.FileResolver.Mods.Select(mod => mod.ID),
                    Is.EqualTo(new[] { "example" })
                );
            }
            finally
            {
                if (previous == null)
                    File.Delete(settings);
                else
                    File.WriteAllText(settings, previous);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [TestCase(null)]
        [TestCase("")]
        public void UpdateContentSelection_ExistingModHasBlankVersion_UsesInstalledRelease(
            string rememberedVersion
        )
        {
            WithSettingsFile(path =>
            {
                string settings = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
                string previous = File.Exists(settings) ? File.ReadAllText(settings) : null;
                try
                {
                    string root = Path.Combine(Path.GetDirectoryName(path), "Content");
                    ContentPack pack = TestPackFixture.Install(root);
                    var preferences = new UserContentSettings
                    {
                        ActivePackID = pack.Definition.ID,
                        ActivePackVersion = pack.Definition.Version,
                    };
                    preferences.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "existing" },
                        new[] { rememberedVersion },
                        pack.Definition.Version
                    );
                    Directory.CreateDirectory(Path.GetDirectoryName(settings));
                    File.WriteAllText(
                        settings,
                        JsonUtility.ToJson(new UserSettingsModel { Content = preferences })
                    );
                    foreach (string id in new[] { "existing", "new" })
                    {
                        string modRoot = Path.Combine(
                            ContentFileResolver.ResolveModsRootPath(root),
                            id
                        );
                        Directory.CreateDirectory(modRoot);
                        File.WriteAllText(
                            Path.Combine(modRoot, "mod.xml"),
                            $"<ContentModDefinition><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentModDefinition>"
                        );
                    }

                    UserSettingsManager.UpdateContentSelection(
                        root,
                        null,
                        null,
                        new[]
                        {
                            new InstalledModContent
                            {
                                ID = "new",
                                Version = "1.0.0",
                                BasePackID = pack.Definition.ID,
                                BasePackVersion = pack.Definition.Version,
                            },
                        },
                        true
                    );

                    var saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(new[] { "existing", "new" })
                    );
                    Assert.That(
                        saved.GetModVersions(pack.Definition.ID),
                        Is.EqualTo(new[] { "1.0.0", "1.0.0" })
                    );
                    var recoveries = new List<string>();
                    var loaded = ContentPackLoader.OpenActive(
                        root,
                        saved.ActivePackID,
                        saved.ActiveScenarioID,
                        saved.DisabledModIDs,
                        saved.GetModLoadOrder,
                        recoveries.Add,
                        saved.GetModVersions,
                        saved.GetPackVersion
                    );
                    Assert.That(recoveries, Is.Empty);
                    Assert.That(loaded.FileResolver.Mods.Count, Is.EqualTo(2));
                }
                finally
                {
                    if (previous == null)
                        File.Delete(settings);
                    else
                        File.WriteAllText(settings, previous);
                }
            });
        }

        [TestCase("2.0.0", false)]
        [TestCase("1.0.0", true)]
        [TestCase(null, true)]
        [TestCase("", true)]
        public void UpdateContentSelection_RemovingModRelease_DisablesOnlyMatchingOrLegacySelections(
            string selectedVersion,
            bool disabled
        )
        {
            WithSettingsFile(path =>
            {
                string settings = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
                string previous = File.Exists(settings) ? File.ReadAllText(settings) : null;
                try
                {
                    string root = Path.Combine(Path.GetDirectoryName(path), "Content");
                    ContentPack pack = TestPackFixture.Install(root);
                    var preferences = new UserContentSettings
                    {
                        ActivePackID = pack.Definition.ID,
                        ActivePackVersion = pack.Definition.Version,
                        DisabledModIDs = new[] { "unrelated" },
                    };
                    preferences.SetModLoadOrder(
                        pack.Definition.ID,
                        new[] { "example" },
                        selectedVersion == null ? null : new[] { selectedVersion },
                        pack.Definition.Version
                    );
                    Directory.CreateDirectory(Path.GetDirectoryName(settings));
                    File.WriteAllText(
                        settings,
                        JsonUtility.ToJson(new UserSettingsModel { Content = preferences })
                    );
                    string modRoot = Path.Combine(
                        ContentFileResolver.ResolveModsRootPath(root),
                        "newer"
                    );
                    Directory.CreateDirectory(modRoot);
                    File.WriteAllText(
                        Path.Combine(modRoot, "mod.xml"),
                        $"<ContentModDefinition><ID>example</ID><DisplayName>Example</DisplayName><Version>2.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentModDefinition>"
                    );

                    UserSettingsManager.UpdateContentSelection(
                        root,
                        null,
                        null,
                        new[]
                        {
                            new InstalledModContent
                            {
                                ID = "example",
                                Version = "1.0.0",
                                BasePackID = pack.Definition.ID,
                                BasePackVersion = pack.Definition.Version,
                            },
                        },
                        false
                    );

                    UserContentSettings saved = UserSettingsManager.ReadContentSelection();
                    Assert.That(
                        saved.DisabledModIDs,
                        Is.EquivalentTo(
                            disabled ? new[] { "unrelated", "example" } : new[] { "unrelated" }
                        )
                    );
                    Assert.That(
                        saved.GetModLoadOrder(pack.Definition.ID),
                        Is.EqualTo(disabled ? Array.Empty<string>() : new[] { "example" })
                    );
                    var recoveries = new List<string>();
                    ContentPack loaded = ContentPackLoader.OpenActive(
                        root,
                        saved.ActivePackID,
                        saved.ActiveScenarioID,
                        saved.DisabledModIDs,
                        saved.GetModLoadOrder,
                        recoveries.Add,
                        saved.GetModVersions,
                        saved.GetPackVersion
                    );
                    Assert.That(recoveries, Is.Empty);
                    Assert.That(
                        loaded.FileResolver.Mods.Select(mod => mod.Version),
                        Is.EqualTo(disabled ? Array.Empty<string>() : new[] { "2.0.0" })
                    );
                }
                finally
                {
                    if (previous == null)
                        File.Delete(settings);
                    else
                        File.WriteAllText(settings, previous);
                }
            });
        }

        [Test]
        public void Save_OnlyDisabledModMoves_PersistsItsNewPosition()
        {
            WithSettingsFile(path =>
            {
                var settings = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var content = settings.Load().Content;
                string[] enabled = { "first", "second" };
                string[] versions = { "1.0.0", "2.0.0" };
                content.SetModLoadOrder(
                    "pack",
                    enabled,
                    versions,
                    "1.0.0",
                    new[] { "first", "disabled", "second" }
                );
                settings.Save();

                string[] moved = { "disabled", "first", "second" };
                settings.Settings.Content.SetModLoadOrder(
                    "pack",
                    enabled,
                    versions,
                    "1.0.0",
                    moved
                );
                settings.Save();

                var reopened = settings.Load().Content;
                Assert.That(reopened.GetPreferredModOrder("pack", "1.0.0"), Is.EqualTo(moved));
                Assert.That(reopened.GetModLoadOrder("pack", "1.0.0"), Is.EqualTo(enabled));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Load_SettingsLockedAtStartup_PreservesPreferencesOnQuit(bool lockedThroughLoad)
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var saved = new UserSettingsModel();
                    saved.Audio.MasterVolume = 0.27f;
                    saved.Gameplay.AutosaveIntervalTicks = 57;
                    saved.Content.SetActivePack(
                        pack.Definition.ID,
                        pack.Definition.Version,
                        pack.Scenario.ID
                    );
                    saved.Content.SetModLoadOrder(pack.Definition.ID, new[] { "patrol" });
                    File.WriteAllText(path, JsonUtility.ToJson(saved));
                    var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);

                    UserSettingsModel startup;
                    UserContentSettings selection;
                    using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        startup = UserSettingsManager.ReadStartupSettings(out selection);
                        Assert.That(selection.GetModLoadOrder(pack.Definition.ID), Is.Empty);
                        if (lockedThroughLoad)
                            game.Load(startup, selection);
                    }
                    if (!lockedThroughLoad)
                        Assert.That(
                            game.Load(startup, selection).Audio.MasterVolume,
                            Is.EqualTo(0.27f)
                        );
                    Assert.That(
                        game.Settings.Content.GetModLoadOrder(pack.Definition.ID),
                        Is.Empty
                    );
                    Assert.That(
                        game.CaptureSavedContent().GetModLoadOrder(pack.Definition.ID),
                        Is.Empty
                    );
                    Assert.That(
                        game.Settings.Content.ActivePackID,
                        Is.EqualTo(selection.ActivePackID)
                    );
                    game.SaveActiveSettings();

                    var reopened = game.Load();
                    Assert.AreEqual(0.27f, reopened.Audio.MasterVolume);
                    Assert.AreEqual(57, reopened.Gameplay.AutosaveIntervalTicks);
                    CollectionAssert.AreEqual(
                        new[] { "patrol" },
                        reopened.Content.GetModLoadOrder(pack.Definition.ID)
                    );
                }
            );
        }

        [TestCase("{broken")]
        [TestCase("")]
        [TestCase("null")]
        public void SaveActiveSettings_InvalidProfile_KeepsInstalledModsOffAfterRestart(
            string invalid
        )
        {
            WithSettingsFile(path =>
            {
                ContentPack pack = TestPackFixture.Install(
                    Path.Combine(Path.GetDirectoryName(path), "Content")
                );
                WriteCampaignCopy(pack, "patrol", false, false);
                Assert.AreEqual(
                    1,
                    ContentPackLoader.OpenActive(pack.ContentRootPath).FileResolver.Mods.Count
                );
                File.WriteAllText(path, invalid);
                var manager = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                manager.Load();
                manager.SaveActiveSettings();

                var saved = manager.Load().Content;
                var reopened = ContentPackLoader.OpenActive(
                    pack.ContentRootPath,
                    saved.ActivePackID,
                    saved.ActiveScenarioID,
                    saved.DisabledModIDs,
                    saved.GetModLoadOrder
                );
                Assert.That(reopened.FileResolver.Mods, Is.Empty);
                Assert.IsTrue(saved.HasModLoadOrderPreferences);
            });
        }

        [Test]
        public void AcceptAgreement_StartupReadWasLocked_PreservesRecoveredPreferences()
        {
            WithSettingsFile(path =>
            {
                var saved = new UserSettingsModel();
                saved.Audio.MasterVolume = 0.27f;
                saved.Gameplay.AutosaveIntervalTicks = 57;
                saved.Video.ResolutionWidth = 1280;
                saved.Video.ResolutionHeight = 720;
                File.WriteAllText(path, JsonUtility.ToJson(saved));
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    game.Load();

                var agreement = new PlayerAgreement("Agreement", "Privacy");
                game.AcceptAgreement(agreement);
                game.SaveActiveSettings();

                var reopened = JsonUtility.FromJson<UserSettingsModel>(File.ReadAllText(path));
                Assert.IsTrue(agreement.IsAccepted(reopened));
                Assert.AreEqual(0.27f, reopened.Audio.MasterVolume);
                Assert.AreEqual(57, reopened.Gameplay.AutosaveIntervalTicks);
                Assert.AreEqual(1280, reopened.Video.ResolutionWidth);
            });
        }

        [Test]
        public void Save_StartupReadWasLocked_OnlyPersistsChangedPreferences()
        {
            WithSettingsFile(path =>
            {
                var saved = new UserSettingsModel();
                saved.Gameplay.AutosaveIntervalTicks = 57;
                saved.Input.BindingOverridesJson = "existing bindings";
                File.WriteAllText(path, JsonUtility.ToJson(saved));
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    game.Load();

                game.Settings.Analytics.Consent = UserAnalyticsConsent.Denied;
                game.Settings.Gameplay.ShowMissionOdds = false;
                game.Save();
                Assert.IsFalse(
                    JsonUtility
                        .FromJson<UserSettingsModel>(File.ReadAllText(path))
                        .Gameplay.ShowMissionOdds
                );
                game.Settings.Gameplay.ShowMissionOdds = true;
                game.Save();

                var reopened = game.Load();
                Assert.IsTrue(reopened.Gameplay.ShowMissionOdds);
                Assert.AreEqual(57, reopened.Gameplay.AutosaveIntervalTicks);
                Assert.AreEqual("existing bindings", reopened.Input.BindingOverridesJson);
                Assert.AreEqual(UserAnalyticsConsent.Denied, reopened.Analytics.Consent);
            });
        }

        [Test]
        public void TrySaveModSelection_UnappliedVolumePreview_PreservesCommittedVolume()
        {
            var root = new GameObject("ModSelectionAudio");
            try
            {
                var audio = root.AddComponent<AudioManager>();
                WithSettingsFile(path =>
                {
                    var game = new UserSettingsManager(audio, CreateDisplayManager(), null, path);
                    game.Load();
                    var before = game.CaptureSavedContent();
                    var volume = game.Settings.Audio.MasterVolume;
                    audio.SetMasterVolume(0.27f);
                    game.Settings.Content.SetModLoadOrder("pack", new[] { "patrol" });

                    Assert.IsTrue(game.TrySaveModSelection(before, true));
                    Assert.AreEqual(volume, game.Settings.Audio.MasterVolume);
                    var reopened = game.Load();
                    Assert.AreEqual(volume, reopened.Audio.MasterVolume);
                    CollectionAssert.AreEqual(
                        new[] { "patrol" },
                        reopened.Content.GetModLoadOrder("pack")
                    );
                });
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase("pack", "2.0.0")]
        [TestCase("other", "1.0.0")]
        public void SaveActiveSettings_StartupInfersPackVersion_KeepsNewerEditorChoice(
            string selectedPack,
            string selectedVersion
        )
        {
            WithSettingsFile(path =>
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var editor = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var content = game.Load().Content;
                content.ActivePackID = "pack";
                content.ActiveScenarioID = "first";
                content.HasModLoadOrderPreferences = true;
                game.Save();
                game.Load()
                    .Content.SetModLoadOrder("pack", Array.Empty<string>(), packVersion: "1.0.0");

                editor.Load().Content.SetActivePack(selectedPack, selectedVersion, "second");
                editor.Save();
                game.SaveActiveSettings();

                var saved = editor.Load().Content;
                Assert.AreEqual(selectedPack, saved.ActivePackID);
                Assert.AreEqual(selectedVersion, saved.GetPackVersion(selectedPack));
                Assert.AreEqual("second", saved.ActiveScenarioID);
            });
        }

        [Test]
        public void Save_StartupInfersInactivePackVersion_PreservesReleaseChosenInEditor()
        {
            WithSettingsFile(path =>
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var editor = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                game.Load().Content.SetActivePack("active", "1.0.0", "first");
                game.Save();
                game.Load()
                    .Content.SetModLoadOrder("other", Array.Empty<string>(), packVersion: "1.0.0");
                editor.Load().Content.SetPackVersion("other", "2.0.0");
                editor.Save();
                game.Save();

                Assert.AreEqual("2.0.0", editor.Load().Content.GetPackVersion("other"));
            });
        }

        [Test]
        public void Load_EditorChangesModsDuringStartup_KeepsThePackSnapshotAndLaterEdit()
        {
            WithInstalledSelection(
                (path, pack) =>
                {
                    var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                    var editor = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                    var id = pack.Definition.ID;
                    var version = pack.Definition.Version;
                    var content = new UserContentSettings();
                    content.SetActivePack(id, version, pack.Scenario.ID);
                    content.SetModLoadOrder(id, new[] { "patrol" }, new[] { "1.0.0" }, version);
                    File.WriteAllText(
                        path,
                        JsonUtility.ToJson(new UserSettingsModel { Content = content })
                    );
                    var startup = UserSettingsManager.ReadStartupSettings(out var selection);
                    editor
                        .Load()
                        .Content.SetModLoadOrder(id, Array.Empty<string>(), packVersion: version);
                    editor.Save();

                    game.Load(startup, selection);
                    Assert.That(
                        game.Settings.Content.GetModLoadOrder(id),
                        Is.EqualTo(new[] { "patrol" })
                    );
                    game.Save();

                    Assert.That(editor.Load().Content.GetModLoadOrder(id), Is.Empty);
                }
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_ImplicitEmptyOrderOnDisk_PreservesDisabledModPriority(bool hadOrder)
        {
            WithSettingsFile(path =>
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var content = game.Load().Content;
                content.SetActivePack("pack", "1.0.0", "scenario");
                content.HasModLoadOrderPreferences = true;
                if (hadOrder)
                    content.SetModLoadOrder("pack", Array.Empty<string>());
                game.Save();

                if (hadOrder)
                {
                    var editor = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                    editor.Load().Content.ModLoadOrders = Array.Empty<ContentModOrderPreference>();
                    editor.Save();
                }
                string[] priority = { "second", "first" };
                game.Settings.Content.SetModLoadOrder(
                    "pack",
                    Array.Empty<string>(),
                    preferredModIDs: priority
                );
                game.Save();

                CollectionAssert.AreEqual(
                    priority,
                    game.Load().Content.GetPreferredModOrder("pack", "1.0.0")
                );
            });
        }

        [Test]
        public void SaveActiveSettings_FirstStartupOrder_PreservesEditorSelection()
        {
            WithSettingsFile(path =>
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var editor = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var content = game.Load().Content;
                content.SetActivePack("pack", "1.0.0", "scenario");
                content.HasModLoadOrderPreferences = true;
                game.Save();
                game.Load().Content.SetModLoadOrder("pack", Array.Empty<string>());

                editor
                    .Load()
                    .Content.SetModLoadOrder(
                        "pack",
                        new[] { "patrol" },
                        new[] { "2.0.0" },
                        modProjectFolders: new[] { "draft" }
                    );
                editor.Save();
                game.SaveActiveSettings();

                var saved = editor.Load().Content;
                Assert.That(saved.GetModLoadOrder("pack"), Is.EqualTo(new[] { "patrol" }));
                Assert.That(saved.GetModVersions("pack"), Is.EqualTo(new[] { "2.0.0" }));
                Assert.That(saved.GetModProjectFolders("pack"), Is.EqualTo(new[] { "draft" }));
            });
        }

        [Test]
        public void Save_OnlyPriorityChanges_PreservesConcurrentModSelection()
        {
            WithSettingsFile(path =>
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var editor = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                string[] enabled = { "first", "second" };
                game.Load()
                    .Content.SetModLoadOrder(
                        "pack",
                        enabled,
                        preferredModIDs: new[] { "first", "disabled", "second" }
                    );
                game.Save();
                editor
                    .Load()
                    .Content.SetModLoadOrder(
                        "pack",
                        new[] { "first" },
                        new[] { "2.0.0" },
                        modProjectFolders: new[] { "draft" }
                    );
                editor.Save();

                string[] moved = { "disabled", "first", "second" };
                game.Settings.Content.SetModLoadOrder("pack", enabled, preferredModIDs: moved);
                game.Save();

                var saved = game.Load().Content;
                Assert.That(saved.GetModLoadOrder("pack"), Is.EqualTo(new[] { "first" }));
                Assert.That(saved.GetModVersions("pack"), Is.EqualTo(new[] { "2.0.0" }));
                Assert.That(saved.GetModProjectFolders("pack"), Is.EqualTo(new[] { "draft" }));
                Assert.That(saved.GetPreferredModOrder("pack", ""), Is.EqualTo(moved));
            });
        }

        [Test]
        public void Save_ConcurrentPackReleaseSelections_PreservesBothOrders()
        {
            WithSettingsFile(path =>
            {
                var first = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                first.Load();
                var second = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                second.Load();
                first.Settings.Content.SetModLoadOrder(
                    "anniversary",
                    new[] { "fotg" },
                    new[] { "1.0.0" },
                    "1.0.7"
                );
                second.Settings.Content.SetModLoadOrder(
                    "anniversary",
                    new[] { "other" },
                    new[] { "2.0.0" },
                    "1.0.8"
                );

                first.Save();
                second.Save();

                var reopened = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                UserContentSettings content = reopened.Load().Content;
                Assert.That(
                    content.GetModLoadOrder("anniversary", "1.0.7"),
                    Is.EqualTo(new[] { "fotg" })
                );
                Assert.That(
                    content.GetModVersions("anniversary", "1.0.8"),
                    Is.EqualTo(new[] { "2.0.0" })
                );
            });
        }

        [Test]
        public void Load_ChatSoundPreferenceAbsent_EnablesChatSounds()
        {
            WithSettingsFile(path =>
            {
                File.WriteAllText(path, "{\"Audio\":{\"SfxVolume\":0.5}}");
                var manager = new UserSettingsManager(null, CreateDisplayManager(), null, path);

                Assert.IsTrue(manager.Load().Audio.ChatSoundsEnabled);
            });
        }

        [TestCase("{broken")]
        [TestCase("")]
        public void Save_InvalidSettings_BacksUpOriginalAndWritesCurrentValues(string invalid)
        {
            WithSettingsFile(path =>
            {
                File.WriteAllText(path, invalid);
                var manager = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                manager.Load();
                manager.Settings.Gameplay.ShowMissionOdds = false;

                manager.Save();

                string backup = Directory
                    .GetFiles(Path.GetDirectoryName(path), "user-settings.json.corrupt-*")
                    .Single();
                Assert.That(File.ReadAllText(backup), Is.EqualTo(invalid));
                var reopened = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                Assert.That(reopened.Load().Gameplay.ShowMissionOdds, Is.False);
            });
        }

        [Test]
        public void AcceptAgreement_InvalidSettings_BacksUpOriginalAndRecordsAcceptance()
        {
            WithSettingsFile(path =>
            {
                const string invalid = "{broken";
                File.WriteAllText(path, invalid);
                var manager = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                manager.Load();
                PlayerAgreement agreement = new("Agreement", "Privacy");

                manager.AcceptAgreement(agreement);

                string backup = Directory
                    .GetFiles(Path.GetDirectoryName(path), "user-settings.json.corrupt-*")
                    .Single();
                Assert.That(File.ReadAllText(backup), Is.EqualTo(invalid));
                var reopened = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                Assert.That(agreement.IsAccepted(reopened.Load()), Is.True);
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_SettingsUnavailableAfterLoading_PreservesLoadedContentAndAgreement(
            bool deleted
        )
        {
            WithSettingsFile(path =>
            {
                var manager = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                manager.Load();
                manager.Settings.Content.ActivePackID = "LoadedPack";
                manager.Settings.Content.ActiveScenarioID = "LoadedScenario";
                manager.Settings.Content.DisabledModIDs = new[] { "Addon" };
                PlayerAgreement agreement = new("Agreement", "Privacy");
                manager.AcceptAgreement(agreement);
                const string invalid = "{broken";
                if (deleted)
                    File.Delete(path);
                else
                    File.WriteAllText(path, invalid);

                manager.Save();

                var reopened = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                UserSettingsModel saved = reopened.Load();
                Assert.That(saved.Content.ActivePackID, Is.EqualTo("LoadedPack"));
                Assert.That(saved.Content.ActiveScenarioID, Is.EqualTo("LoadedScenario"));
                Assert.That(saved.Content.DisabledModIDs, Is.EqualTo(new[] { "Addon" }));
                Assert.That(agreement.IsAccepted(saved), Is.True);
                string[] backups = Directory.GetFiles(
                    Path.GetDirectoryName(path),
                    "user-settings.json.corrupt-*"
                );
                Assert.That(backups.Length, Is.EqualTo(deleted ? 0 : 1));
                if (!deleted)
                    Assert.That(File.ReadAllText(backups.Single()), Is.EqualTo(invalid));
            });
        }

        [Test]
        public void Save_SettingsRepairedAfterFallback_PreservesNewerContentAndAgreement()
        {
            WithSettingsFile(path =>
            {
                File.WriteAllText(path, "{broken");
                var manager = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                manager.Load();
                UserSettingsModel latest = new()
                {
                    AcceptedAgreementVersion = "New agreement",
                    Content = new UserContentSettings
                    {
                        ActivePackID = "NewPack",
                        ActiveScenarioID = "NewScenario",
                        DisabledModIDs = new[] { "Addon" },
                    },
                };
                File.WriteAllText(path, JsonUtility.ToJson(latest));
                manager.Settings.Gameplay.ShowMissionOdds = false;

                manager.Save();

                var reopened = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                UserSettingsModel saved = reopened.Load();
                Assert.That(saved.AcceptedAgreementVersion, Is.EqualTo("New agreement"));
                Assert.That(saved.Content.ActivePackID, Is.EqualTo("NewPack"));
                Assert.That(saved.Content.ActiveScenarioID, Is.EqualTo("NewScenario"));
                Assert.That(saved.Content.DisabledModIDs, Is.EqualTo(new[] { "Addon" }));
                Assert.That(saved.Gameplay.ShowMissionOdds, Is.False);
                Assert.That(
                    Directory.GetFiles(Path.GetDirectoryName(path), "user-settings.json.corrupt-*"),
                    Is.Empty
                );
            });
        }

        [Test]
        public void Save_AnotherInstanceChangedContent_PreservesPackAndAddOnsAcrossRepeatedSaves()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "shared-content-settings-" + Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                game.Load();
                game.Settings.Content.ActivePackID = "Original";
                game.Settings.Content.ActiveScenarioID = "OriginalScenario";
                game.Settings.Content.DisabledModIDs = new[] { "EnableMe", "KeepDisabled" };
                game.Save();
                var toolkit = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                toolkit.Load();
                toolkit.Settings.Content.ActivePackID = "NewPack";
                toolkit.Settings.Content.ActiveScenarioID = "NewScenario";
                toolkit.Settings.Content.DisabledModIDs = new[] { "KeepDisabled", "NewDisabled" };
                toolkit.Save();

                game.Settings.Gameplay.ShowMissionOdds = false;
                game.Save();
                game.Settings.Gameplay.ShowMissionOdds = true;
                game.Save();
                var restarted = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                restarted.Load();

                Assert.That(restarted.Settings.Content.ActivePackID, Is.EqualTo("NewPack"));
                Assert.That(restarted.Settings.Content.ActiveScenarioID, Is.EqualTo("NewScenario"));
                CollectionAssert.AreEquivalent(
                    new[] { "KeepDisabled", "NewDisabled" },
                    restarted.Settings.Content.DisabledModIDs
                );
                Assert.That(restarted.Settings.Gameplay.ShowMissionOdds, Is.True);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void Save_BothInstancesChangeDifferentEraOrders_MergesTheOrdersAndVersions()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "game-pack-orders-" + Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                var game = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                var toolkit = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                game.Load();
                toolkit.Load();
                game.Settings.Content.SetModLoadOrder(
                    "classic",
                    new[] { "balance", "art" },
                    new[] { "1.1", "2.0" }
                );
                toolkit.Settings.Content.SetModLoadOrder(
                    "frontier",
                    new[] { "ships" },
                    new[] { "3.0" }
                );
                toolkit.Save();

                game.Save();

                toolkit.Load();
                Assert.That(
                    toolkit.Settings.Content.GetModVersions("classic"),
                    Is.EqualTo(new[] { "1.1", "2.0" })
                );
                Assert.That(
                    toolkit.Settings.Content.GetModVersions("frontier"),
                    Is.EqualTo(new[] { "3.0" })
                );
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void Save_BothInstancesChangeDifferentAddOns_MergesTheirChanges()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "shared-content-settings-" + Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                var first = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                first.Load();
                first.Settings.Content.ActivePackID = "Pack";
                first.Settings.Content.DisabledModIDs = new[] { "EnableMe" };
                first.Save();
                var second = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                second.Load();
                second.Settings.Content.DisabledModIDs = new[] { "EnableMe", "DisableMe" };
                second.Save();

                first.Settings.Content.DisabledModIDs = Array.Empty<string>();
                first.Save();

                var restarted = new UserSettingsManager(null, CreateDisplayManager(), null, path);
                restarted.Load();
                CollectionAssert.AreEqual(
                    new[] { "DisableMe" },
                    restarted.Settings.Content.DisabledModIDs
                );
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_UnrecoverableRebind_PreservesSavedBindings(bool reapply)
        {
            InputTestFixture fixture = new();
            fixture.Setup();
            GameObject root = new("UnrecoverableInputManager");
            InputManager input = root.AddComponent<InputManager>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            string directory = Path.Combine(
                Path.GetTempPath(),
                "rebellion2-input-recovery-" + Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                UserSettingsManager settings = new(null, CreateDisplayManager(), input, path);
                settings.Load();
                InputAction oldAction = input.Asset.FindAction("Strategy/ShowTroopers", true);
                oldAction.ApplyBindingOverride(0, "<Keyboard>/t");
                settings.Save();
                string savedBindings = settings.Settings.Input.BindingOverridesJson;
                InputAction action = input.Asset.FindAction("Strategy/IncreaseGameSpeed", true);
                using OptionsBindingSession session = new(input);
                session.Rebuild();
                int row = session
                    .Rows.Select((binding, index) => (binding, index))
                    .Single(item => item.binding.Action == "Increase Game Speed")
                    .index;
                session.BeginRebind(row, false);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                InputSystem.Update();
                fixture.currentTime += 0.1;
                InputSystem.Update();
                InputSystem.Update();
                session.Changed += () =>
                {
                    action.ChangeBinding(0).Erase();
                    throw new InvalidOperationException("Injected unrecoverable shortcut edit.");
                };
                LogAssert.Expect(LogType.Error, new Regex("Shortcut rebinding failed:"));
                session.ResolveConflict(true);
                settings.Settings.Gameplay.ShowMissionOdds = false;

                settings.Save();
                if (reapply)
                    settings.Apply();

                UserSettingsModel persisted = JsonUtility.FromJson<UserSettingsModel>(
                    File.ReadAllText(path)
                );
                Assert.AreEqual(savedBindings, persisted.Input.BindingOverridesJson);
                Assert.IsFalse(persisted.Gameplay.ShowMissionOdds);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                fixture.TearDown();
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void Save_LegacyTemporaryFileIsExclusivelyOwned_PublishesSettingsWithoutTouchingOtherWriter()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "rebellion2-settings-" + Guid.NewGuid().ToString("N")
            );
            string path = Path.Combine(directory, "user-settings.json");
            string legacyTemporaryPath = path + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                byte[] sentinel = Encoding.UTF8.GetBytes("another writer's pending settings");
                using FileStream otherWriter = new FileStream(
                    legacyTemporaryPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
                otherWriter.Write(sentinel, 0, sentinel.Length);
                otherWriter.Flush(true);
                UserSettingsManager manager = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );
                manager.Load();
                manager.Settings.Gameplay.ShowMissionOdds = false;

                manager.Save();

                UserSettingsModel restored = JsonUtility.FromJson<UserSettingsModel>(
                    File.ReadAllText(path)
                );
                Assert.That(restored.Gameplay.ShowMissionOdds, Is.False);
                otherWriter.Position = 0;
                byte[] unchanged = new byte[sentinel.Length];
                Assert.That(
                    otherWriter.Read(unchanged, 0, unchanged.Length),
                    Is.EqualTo(sentinel.Length)
                );
                CollectionAssert.AreEqual(sentinel, unchanged);
                CollectionAssert.AreEqual(
                    new[] { legacyTemporaryPath },
                    Directory.GetFiles(directory, "*.tmp")
                );
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void Load_LegacyInterfaceLaunchSpeed_MigratesToGameplaySettings()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-settings-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(path, "{\"UserInterface\":{\"GameLaunchSpeed\":5}}\n");
                UserSettingsManager settings = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );

                settings.Load();

                Assert.AreEqual(GameLaunchSpeed.Fast, settings.Settings.Gameplay.GameLaunchSpeed);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SaveThenLoad_Default_RestoresRuntimeBindingOverridesFromDisk()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-settings-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            GameObject firstRoot = new GameObject("FirstInputManager");
            GameObject secondRoot = null;
            try
            {
                InputManager firstInput = firstRoot.AddComponent<InputManager>();
                DisplayManager display = CreateDisplayManager();
                UserSettingsManager firstSettings = new UserSettingsManager(
                    null,
                    display,
                    firstInput,
                    path
                );
                firstSettings.Load();
                InputAction firstAction = firstInput.Asset.FindAction(
                    "Strategy/ShowTroopers",
                    true
                );
                int firstPrimary = FindBinding(firstAction, "Primary");
                firstAction.ApplyBindingOverride(firstPrimary, "<Keyboard>/n");
                firstSettings.Save();

                UnityEngine.Object.DestroyImmediate(firstRoot);
                firstRoot = null;
                secondRoot = new GameObject("SecondInputManager");
                InputManager secondInput = secondRoot.AddComponent<InputManager>();
                UserSettingsManager secondSettings = new UserSettingsManager(
                    null,
                    display,
                    secondInput,
                    path
                );
                secondSettings.Load();

                Assert.AreEqual(
                    "<Keyboard>/n",
                    secondInput
                        .Asset.FindAction("Strategy/ShowTroopers", true)
                        .bindings[
                            FindBinding(
                                secondInput.Asset.FindAction("Strategy/ShowTroopers", true),
                                "Primary"
                            )
                        ]
                        .effectivePath
                );
            }
            finally
            {
                if (firstRoot != null)
                    UnityEngine.Object.DestroyImmediate(firstRoot);
                if (secondRoot != null)
                    UnityEngine.Object.DestroyImmediate(secondRoot);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SaveThenLoad_Default_RestoresMissionOddsVisibilityFromDisk()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-settings-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                DisplayManager display = CreateDisplayManager();
                UserSettingsManager firstSettings = new UserSettingsManager(
                    null,
                    display,
                    null,
                    path
                );
                firstSettings.Load();
                firstSettings.Settings.Gameplay.ShowMissionOdds = false;
                firstSettings.Save();

                UserSettingsManager secondSettings = new UserSettingsManager(
                    null,
                    display,
                    null,
                    path
                );
                secondSettings.Load();

                Assert.IsFalse(secondSettings.Settings.Gameplay.ShowMissionOdds);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SaveThenLoad_Default_RestoresDisabledModsFromDisk()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-settings-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                DisplayManager display = CreateDisplayManager();
                UserSettingsManager firstSettings = new UserSettingsManager(
                    null,
                    display,
                    null,
                    path
                );
                firstSettings.Load();
                firstSettings.Settings.Content.DisabledModIDs = new[] { "dummy-mod" };
                firstSettings.Save();

                UserSettingsManager secondSettings = new UserSettingsManager(
                    null,
                    display,
                    null,
                    path
                );
                secondSettings.Load();

                CollectionAssert.AreEqual(
                    new[] { "dummy-mod" },
                    secondSettings.Settings.Content.DisabledModIDs
                );
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SaveThenLoad_AnalyticsDenied_RestoresConsentFromDisk()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-settings-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                DisplayManager display = CreateDisplayManager();
                UserSettingsManager firstSettings = new UserSettingsManager(
                    null,
                    display,
                    null,
                    path
                );
                firstSettings.Load();
                firstSettings.Settings.Analytics.Consent = UserAnalyticsConsent.Denied;
                firstSettings.Save();

                UserSettingsManager secondSettings = new UserSettingsManager(
                    null,
                    display,
                    null,
                    path
                );
                secondSettings.Load();

                Assert.AreEqual(
                    UserAnalyticsConsent.Denied,
                    secondSettings.Settings.Analytics.Consent
                );
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SaveThenLoad_AgreementAccepted_RestoresAcceptanceWithoutEnablingAnalytics()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-agreement-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                PlayerAgreement agreement = new PlayerAgreement("Agreement", "Privacy");
                UserSettingsManager first = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );
                first.Load();
                first.AcceptAgreement(agreement);

                UserSettingsManager second = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );
                second.Load();

                Assert.IsTrue(agreement.IsAccepted(second.Settings));
                Assert.AreEqual(UserAnalyticsConsent.Undecided, second.Settings.Analytics.Consent);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_OtherInstanceAcceptedDocuments_PreservesLatestAcceptance(
            bool previouslyAccepted
        )
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-agreement-{Guid.NewGuid():N}"
            );
            string path = Path.Combine(directory, "user-settings.json");
            try
            {
                UserSettingsManager stale = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );
                stale.Load();
                if (previouslyAccepted)
                    stale.AcceptAgreement(new PlayerAgreement("Earlier agreement", "Privacy"));
                UserSettingsManager active = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    path
                );
                active.Load();
                PlayerAgreement agreement = new PlayerAgreement("Current agreement", "Privacy");
                active.AcceptAgreement(agreement);

                stale.Settings.Gameplay.ShowMissionOdds = false;
                stale.Save();
                active.Load();

                Assert.IsTrue(agreement.IsAccepted(active.Settings));
                Assert.IsFalse(active.Settings.Gameplay.ShowMissionOdds);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void AcceptAgreement_SaveFails_DoesNotRetainAcceptance()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-agreement-{Guid.NewGuid():N}"
            );
            Directory.CreateDirectory(directory);
            try
            {
                UserSettingsManager manager = new UserSettingsManager(
                    null,
                    CreateDisplayManager(),
                    null,
                    directory
                );
                manager.Load();
                PlayerAgreement agreement = new PlayerAgreement("Agreement", "Privacy");

                Assert.Catch<SystemException>(() => manager.AcceptAgreement(agreement));

                Assert.IsFalse(agreement.IsAccepted(manager.Settings));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void Apply_AnalyticsGranted_AppliesConsentToRuntime()
        {
            RecordingAnalyticsConsentRuntime analyticsRuntime =
                new RecordingAnalyticsConsentRuntime();
            UserSettingsManager settings = new UserSettingsManager(
                null,
                CreateDisplayManager(),
                null,
                null,
                analyticsRuntime
            );
            settings.Load();
            settings.Settings.Analytics.Consent = UserAnalyticsConsent.Granted;

            settings.Apply();

            Assert.AreEqual(UserAnalyticsConsent.Granted, analyticsRuntime.AppliedConsent);
        }

        /// <summary>
        /// Creates a deterministic display manager that does not mutate the test runner display.
        /// </summary>
        /// <returns>The created display manager.</returns>
        private static DisplayManager CreateDisplayManager()
        {
            return new DisplayManager(
                () => new[] { new Vector2Int(1920, 1080) },
                () => new Vector2Int(1920, 1080),
                (_, _, _) => { }
            );
        }

        /// <summary>
        /// Isolates shared content preferences and a complete native pack for selection tests.
        /// </summary>
        /// <param name="scenario">The operation receiving the shared preferences path and isolated content.</param>
        private static void WithInstalledSelection(Action<string, ContentPack> scenario)
        {
            string path = Path.Combine(UserDataPaths.GameRoot, "user-settings.json");
            string previous = File.Exists(path) ? File.ReadAllText(path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                WithSettingsFile(temporary =>
                    scenario(
                        path,
                        TestPackFixture.Install(
                            Path.Combine(Path.GetDirectoryName(temporary), "Content")
                        )
                    )
                );
            }
            finally
            {
                if (previous == null)
                    File.Delete(path);
                else
                    File.WriteAllText(path, previous);
            }
        }

        /// <summary>
        /// Writes a project or installed copy with the same release identity.
        /// </summary>
        /// <param name="pack">The compatible game pack.</param>
        /// <param name="id">The mod identifier and folder name.</param>
        /// <param name="project">Whether this is a working copy.</param>
        /// <param name="campaign">Whether the copy supplies the custom campaign.</param>
        /// <returns>The copy selected by the Library.</returns>
        private static InstalledModContent WriteCampaignCopy(
            ContentPack pack,
            string id,
            bool project,
            bool campaign
        )
        {
            string parent = project
                ? ContentFileResolver.ResolveProjectsRootPath(pack.ContentRootPath)
                : ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath);
            string folder = Path.Combine(parent, id);
            Directory.CreateDirectory(folder);
            var mod = ContentModDefinition.Create(id, "1.0.0", id, pack.Definition);
            File.WriteAllText(
                Path.Combine(folder, "mod.xml"),
                SerializationHelper.Serialize(mod),
                Encoding.Unicode
            );
            if (campaign)
                TestPackFixture.AddCampaign(
                    Path.Combine(folder, "Content", "Pack"),
                    pack,
                    "custom"
                );
            return new InstalledModContent
            {
                ID = id,
                Version = mod.Version,
                BasePackID = mod.BasePackID,
                BasePackVersion = mod.BasePackVersion,
                ProjectRoot = project ? folder : null,
            };
        }

        /// <summary>
        /// Starts with a clean profile and verifies the initial campaign loads.
        /// </summary>
        /// <param name="path">The isolated settings file.</param>
        /// <param name="pack">The compatible game pack.</param>
        /// <param name="mods">The initial selection in load order.</param>
        private static void SelectCampaign(
            string path,
            ContentPack pack,
            params InstalledModContent[] mods
        )
        {
            File.WriteAllText(
                path,
                JsonUtility.ToJson(
                    new UserSettingsModel
                    {
                        Content = new UserContentSettings { HasModLoadOrderPreferences = true },
                    }
                )
            );
            UserSettingsManager.UpdateContentSelection(
                pack.ContentRootPath,
                pack.Definition.ID,
                "custom",
                mods,
                true,
                pack.Definition.Version
            );
            Assert.That(
                TestPackFixture.RestartWithSelection(pack).Scenario.ID,
                Is.EqualTo("custom")
            );
        }

        /// <summary>
        /// Creates one compatible native add-on without changing any campaign data.
        /// </summary>
        /// <param name="pack">The compatible game pack.</param>
        /// <param name="folder">The distinct installation folder.</param>
        /// <param name="id">The add-on identity.</param>
        /// <param name="version">The add-on release.</param>
        /// <param name="basePackID">An alternative installed pack for the add-on.</param>
        /// <returns>The native identity used by content-selection commands.</returns>
        private static InstalledModContent WriteSelectionMod(
            ContentPack pack,
            string folder,
            string id,
            string version,
            string basePackID = null
        )
        {
            basePackID ??= pack.Definition.ID;
            string root = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                folder
            );
            Directory.CreateDirectory(root);
            File.WriteAllText(
                Path.Combine(root, "mod.xml"),
                $"<ContentModDefinition><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>{version}</Version><BasePackID>{basePackID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentModDefinition>"
            );
            return new InstalledModContent
            {
                ID = id,
                Version = version,
                BasePackID = basePackID,
                BasePackVersion = pack.Definition.Version,
            };
        }

        /// <summary>
        /// Runs a persistence check with a settings file and backups owned by this fixture.
        /// </summary>
        /// <param name="scenario">The operation using the isolated settings path.</param>
        private static void WithSettingsFile(Action<string> scenario)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "user-settings-recovery-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            try
            {
                scenario(Path.Combine(directory, "user-settings.json"));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// Finds a top-level authored binding by name.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="name">The name.</param>
        /// <returns>The matching binding.</returns>
        private static int FindBinding(InputAction action, string name)
        {
            for (int index = 0; index < action.bindings.Count; index++)
            {
                if (
                    !action.bindings[index].isPartOfComposite
                    && action.bindings[index].name == name
                )
                    return index;
            }
            Assert.Fail($"Binding '{name}' was not found on {action}.");
            return -1;
        }

        private sealed class RecordingAnalyticsConsentRuntime : IAnalyticsConsentRuntime
        {
            internal UserAnalyticsConsent AppliedConsent { get; private set; }

            /// <summary>
            /// Records the applied analytics consent choice.
            /// </summary>
            /// <param name="settings">The analytics settings being applied.</param>
            public void ApplyConsent(UserAnalyticsSettings settings)
            {
                AppliedConsent = settings.Consent;
            }
        }
    }
}
