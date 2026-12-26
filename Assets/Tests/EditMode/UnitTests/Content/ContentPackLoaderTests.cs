using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.Schema;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Scripting;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;
using UnityEngine;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentPackLoaderTests
    {
        private const string _fixtureSchemaXml =
            @"<?xml version=""1.0"" encoding=""utf-8""?>
<xs:schema xmlns:xs=""http://www.w3.org/2001/XMLSchema"">
  <xs:element name=""GameConfig"">
    <xs:complexType>
      <xs:all>
        <xs:element name=""Movement"">
          <xs:complexType>
            <xs:all>
              <xs:element name=""DistanceDivisor"" type=""xs:decimal""/>
            </xs:all>
          </xs:complexType>
        </xs:element>
        <xs:element name=""Research"">
          <xs:complexType>
            <xs:all>
              <xs:element name=""BaseResearchPoints"" type=""xs:integer""/>
            </xs:all>
          </xs:complexType>
        </xs:element>
        <xs:element name=""DifficultyModifiers"" minOccurs=""0"">
          <xs:complexType>
            <xs:sequence>
              <xs:element name=""Entry"" minOccurs=""0"" maxOccurs=""unbounded"">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name=""Key"" type=""xs:string""/>
                    <xs:element name=""Value"">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name=""GameModifier"">
                            <xs:complexType>
                              <xs:all>
                                <xs:element name=""MissionExecutionSpeedIncreasePercent"" type=""xs:nonNegativeInteger""/>
                                <xs:element name=""DetectionRatingMultiplier"" type=""xs:decimal""/>
                                <xs:element name=""MaintenanceCapacityPercent"" type=""xs:nonNegativeInteger""/>
                              </xs:all>
                            </xs:complexType>
                          </xs:element>
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:sequence>
          </xs:complexType>
        </xs:element>
      </xs:all>
    </xs:complexType>
  </xs:element>
</xs:schema>";
        private const string _fixtureDefaultsXml =
            "<GameConfig><Movement><DistanceDivisor>5</DistanceDivisor></Movement></GameConfig>";
        private const string _fixtureCompleteDefaultsXml =
            "<GameConfig><Movement><DistanceDivisor>5</DistanceDivisor></Movement>"
            + "<Research><BaseResearchPoints>1</BaseResearchPoints></Research></GameConfig>";
        private const string _fixtureDifficultyDefaultsXml =
            "<GameConfig><Movement><DistanceDivisor>5</DistanceDivisor></Movement>"
            + "<Research><BaseResearchPoints>1</BaseResearchPoints></Research>"
            + "<DifficultyModifiers><Entry><Key>Hard</Key><Value><GameModifier>"
            + "<MissionExecutionSpeedIncreasePercent>37</MissionExecutionSpeedIncreasePercent>"
            + "<DetectionRatingMultiplier>1.375</DetectionRatingMultiplier>"
            + "<MaintenanceCapacityPercent>150</MaintenanceCapacityPercent>"
            + "</GameModifier></Value></Entry></DifficultyModifiers></GameConfig>";

        [TestCase("ALLIANCE", true)]
        [TestCase("DEFAULT", false)]
        public void ResolveThemePaths_DeprecatedNeutralReference_UsesItOnlyAsFallback(
            string registeredFaction,
            bool usesLegacyTheme
        )
        {
            ContentPackDefinition definition =
                ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(
                    "<ContentPack><ThemePaths><Path>Data/current.xml</Path></ThemePaths>"
                        + "<NeutralThemePath>Data/legacy.xml</NeutralThemePath></ContentPack>"
                );
            string registeredTheme =
                "<FactionThemes><FactionTheme>"
                + $"<FactionInstanceID>{registeredFaction}</FactionInstanceID>"
                + "</FactionTheme></FactionThemes>";

            Assert.That(
                ContentPackLoader.ResolveThemePaths(
                    definition,
                    Array.Empty<ContentFactionDefinition>(),
                    _ => registeredTheme
                ),
                Is.EqualTo(
                    usesLegacyTheme
                        ? new[] { "Data/current.xml", "Data/legacy.xml" }
                        : new[] { "Data/current.xml" }
                )
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ResolveThemePaths_RoundTrippedMixedThemeReferences_PreservesPrecedence(
            bool usePackageManifest,
            bool hasExplicitNeutral
        )
        {
            ContentPackDefinition definition =
                ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(
                    "<ContentPack><ThemePaths><Path>Data/current.xml</Path></ThemePaths>"
                        + "<NeutralThemePath>Data/legacy.xml</NeutralThemePath></ContentPack>"
                );
            string manifest = Path.Combine(Path.GetTempPath(), $"theme-{Guid.NewGuid():N}.xml");
            try
            {
                ContentDefinitionSerializer.Serialize(manifest, definition, usePackageManifest);
                ContentPackDefinition reloaded =
                    ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);

                string factionId = hasExplicitNeutral ? "DEFAULT" : "ALLIANCE";
                string theme =
                    "<FactionThemes><FactionTheme>"
                    + $"<FactionInstanceID>{factionId}</FactionInstanceID>"
                    + "</FactionTheme></FactionThemes>";
                Assert.That(
                    ContentPackLoader.ResolveThemePaths(
                        reloaded,
                        Array.Empty<ContentFactionDefinition>(),
                        _ => theme
                    ),
                    Is.EqualTo(
                        hasExplicitNeutral
                            ? new[] { "Data/current.xml" }
                            : new[] { "Data/current.xml", "Data/legacy.xml" }
                    )
                );
            }
            finally
            {
                File.Delete(manifest);
            }
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenActive_TacticalAssetAddresses_ResolveEveryDeclaredResource()
        {
            ContentPack pack = TestContent.Pack;
            GameDataCatalog data = pack.GameData;
            SpaceCombatTheme[] themes = data
                .FactionThemes.Select(theme => theme.SpaceCombat)
                .Where(theme => theme != null)
                .ToArray();
            string[] addresses = themes
                .SelectMany(theme =>
                    theme
                        .Hud.Select(image => image.Path)
                        .Append(theme.BackgroundImagePath)
                        .Concat(
                            theme.Effects.SelectMany(effect =>
                                (effect.FramePaths ?? Enumerable.Empty<string>()).Append(
                                    effect.ModelPath
                                )
                            )
                        )
                        .Concat(
                            theme
                                .SoundEffects.Concat(theme.VoiceSet)
                                .SelectMany(cue => cue.Variants)
                        )
                        .Append(theme.AttackRunSuccessMoviePath)
                        .Append(theme.AttackRunFailureMoviePath)
                )
                .Concat(
                    data.PlanetSectors.SelectMany(sector =>
                        sector.GetChildren<Planet>().Select(planet => planet.SpaceCombatImagePath)
                    )
                )
                .Concat(data.CapitalShips.SelectMany(ship => ModelPaths(ship.Model)))
                .Concat(data.Starfighters.SelectMany(fighter => ModelPaths(fighter.Model)))
                .Concat(
                    data.CapitalShips.SelectMany(ship => ship.GetHardpoints())
                        .Concat(data.Starfighters.SelectMany(fighter => fighter.GetHardpoints()))
                        .SelectMany(mount => mount.Banks)
                        .SelectMany(WeaponPaths)
                )
                .Where(address => !string.IsNullOrWhiteSpace(address))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            Assert.IsNotEmpty(addresses);
            foreach (string address in addresses)
                Assert.IsNotNull(
                    pack.FileResolver.ResolveFile(address, ".png", ".glb", ".wav", ".mp4"),
                    $"Missing tactical combat resource: {address}"
                );

            static System.Collections.Generic.IEnumerable<string> WeaponPaths(WeaponBank bank) =>
                (bank.FiringSoundPaths ?? Enumerable.Empty<string>())
                    .Concat(bank.Projectile?.ShieldImpactSoundPaths ?? Enumerable.Empty<string>())
                    .Concat(bank.Projectile?.HullImpactSoundPaths ?? Enumerable.Empty<string>())
                    .Append(bank.Projectile?.ModelPath)
                    .Concat(
                        new[]
                        {
                            bank.Projectile?.TrailEffect,
                            bank.Projectile?.ShieldImpactEffect,
                            bank.Projectile?.HullImpactEffect,
                        }
                            .Where(effect => effect != null)
                            .SelectMany(effect =>
                                (effect.FramePaths ?? Enumerable.Empty<string>()).Append(
                                    effect.ModelPath
                                )
                            )
                    );

            static System.Collections.Generic.IEnumerable<string> ModelPaths(ShipModel model) =>
                model == null
                    ? Enumerable.Empty<string>()
                    : (model.LevelOfDetails ?? new())
                        .Select(level => level.SpritePaths)
                        .Where(detail => detail != null)
                        .SelectMany(detail => detail)
                        .Append(model.ModelPath)
                        .Append(model.BillboardImagePath)
                        .Append(model.ConstructionBillboardImagePath);
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenActive_TacticalRoster_ContainsEveryAuthoredShipAndFighter()
        {
            GameDataCatalog data = TestContent.Pack.GameData;
            string[] authoredTypeIDs = data
                .CapitalShips.Select(ship => ship.TypeID)
                .Concat(data.Starfighters.Select(fighter => fighter.TypeID))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            string[] tacticalTypeIDs = data
                .CapitalShips.Where(ship =>
                    !string.IsNullOrWhiteSpace(ship.Model?.ModelPath)
                    || ship.Model?.BillboardImagePath != null
                )
                .Select(ship => ship.TypeID)
                .Concat(
                    data.Starfighters.Where(fighter =>
                            fighter.Model is { } artwork
                            && (
                                !string.IsNullOrWhiteSpace(artwork.ModelPath)
                                || artwork.LevelOfDetails?.Any(level =>
                                    level.SpritePaths is { Count: > 0 }
                                ) == true
                            )
                        )
                        .Select(fighter => fighter.TypeID)
                )
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            Assert.IsNotEmpty(authoredTypeIDs);
            CollectionAssert.AreEquivalent(authoredTypeIDs, tacticalTypeIDs);
        }

        [TestCase("campaign")]
        [TestCase("discovery")]
        [TestCase("resolver")]
        [TestCase("saved")]
        public void OpenDefaultScenario_ForgottenVersion_LoadsWithoutRestoringOldPins(
            string boundary
        )
        {
            WithEmptyInstallation(root =>
            {
                var pack = TestPackFixture.Install(root);
                var preferences = new UserContentSettings();
                preferences.SetModLoadOrder(
                    pack.Definition.ID,
                    new[] { "missing-old-mod" },
                    new[] { "1.0.0" },
                    pack.Definition.Version
                );
                preferences.SetPackVersion(pack.Definition.ID, "");
                string version = preferences.GetPackVersion(pack.Definition.ID);
                if (boundary == "saved")
                {
                    Assert.That(
                        () =>
                            ContentPackLoader.OpenSaved(
                                root,
                                new Rebellion.Game.GameMetadata
                                {
                                    PackID = pack.Definition.ID,
                                    PackVersion = version,
                                    ScenarioID = pack.Scenario.ID,
                                    ModIDs = Array.Empty<string>(),
                                    ModVersions = Array.Empty<string>(),
                                }
                            ),
                        Throws.Exception
                    );
                }
                else if (boundary == "campaign")
                {
                    var opened = ContentPackLoader.OpenDefaultScenario(
                        root,
                        pack.Definition.ID,
                        preferences.DisabledModIDs,
                        preferences.GetModLoadOrder(pack.Definition.ID),
                        appliedModVersions: preferences.GetModVersions(pack.Definition.ID),
                        packVersion: version
                    );
                    Assert.That(opened.Definition.Version, Is.EqualTo(pack.Definition.Version));
                    Assert.That(opened.FileResolver.Mods, Is.Empty);
                }
                else if (boundary == "discovery")
                {
                    var resolver = ContentPackLoader.DiscoverModResolver(
                        root,
                        pack.Definition.ID,
                        preferences.DisabledModIDs,
                        preferences.GetModLoadOrder(pack.Definition.ID),
                        packVersion: version
                    );
                    Assert.That(resolver.PackRootPath, Is.EqualTo(pack.PackRootPath));
                    Assert.That(resolver.Mods, Is.Empty);
                }
                else
                    Assert.That(
                        ContentPackLoader
                            .CreatePackResolver(root, pack.Definition.ID, version)
                            .PackRootPath,
                        Is.EqualTo(pack.PackRootPath)
                    );
                Assert.That(preferences.GetPackVersion(pack.Definition.ID), Is.EqualTo(""));
                Assert.That(preferences.GetModLoadOrder(pack.Definition.ID), Is.Empty);
            });
        }

        /// <summary>
        /// Verifies that stock ship suppression is loaded independently from destruction capability.
        /// </summary>
        [Test]
        [Category("RequiresMedia")]
        public void OpenActive_SectorSuppression_LoadsAuthoredShipValues()
        {
            CapitalShip suppressionShip = TestContent.Pack.GameData.CapitalShips.Single(ship =>
                ship.TypeID == "CSEM015"
            );
            CapitalShip ordinaryShip = TestContent.Pack.GameData.CapitalShips.Single(ship =>
                ship.TypeID == "CSEM005"
            );
            Assert.AreEqual(2, suppressionShip.SectorSuppression);
            Assert.IsTrue(suppressionShip.CanDestroyPlanets);
            Assert.AreEqual(0, ordinaryShip.SectorSuppression);
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenActive_DetectionBlockingFacilities_LoadExpectedFlags()
        {
            Building ionCannon = TestContent.Pack.GameData.Buildings.Single(building =>
                building.TypeID == "BDDF03"
            );
            Building[] turbolasers = TestContent
                .Pack.GameData.Buildings.Where(building => building.TypeID is "BDDF01" or "BDDF05")
                .ToArray();

            Assert.IsTrue(ionCannon.IsDetectionBlocker);
            Assert.AreEqual(2, turbolasers.Length);
            Assert.IsTrue(turbolasers.All(building => !building.IsDetectionBlocker));
        }

        [TestCase("MON_MOTHMA", "FNALL1")]
        [TestCase("LEIA_ORGANA", "FNALL1")]
        [TestCase("LUKE_SKYWALKER", "FNALL1")]
        [TestCase("HAN_SOLO", "FNALL1")]
        [TestCase("EMPEROR_PALPATINE", "FNEMP1")]
        [TestCase("DARTH_VADER", "FNEMP1")]
        [Category("RequiresMedia")]
        public void OpenActive_ProtectedMainOfficer_IsAssignedAndCannotBetrayOrBeRecruited(
            string officerID,
            string factionID
        )
        {
            Officer officer = TestContent.Pack.GameData.Officers.Single(item =>
                item.InstanceID == officerID
            );

            Assert.IsFalse(officer.IsRecruitable);
            Assert.IsFalse(officer.CanBetray);
            Assert.AreEqual(factionID, officer.OwnerInstanceID);
            Assert.IsEmpty(officer.RecruitingFactionInstanceIDs);
        }

        [Test]
        [Category("RequiresMedia")]
        public void OpenActive_OfficerTraits_LoadDefinitionsAndAuthoredAssignments()
        {
            GameDataCatalog data = TestContent.Pack.GameData;
            OfficerTraitDefinition smuggler = data.OfficerTraits.Single(trait =>
                trait.ID == "smuggler"
            );
            Officer han = data.Officers.Single(officer => officer.InstanceID == "HAN_SOLO");
            ApplyOfficerTraitAction seatOfPowerGrant = data
                .GameEvents.Single(gameEvent => gameEvent.InstanceID == "EMPEROR_LEADERSHIP_BONUS")
                .Actions.OfType<IfAction>()
                .Single()
                .Actions.OfType<ApplyOfficerTraitAction>()
                .Single();
            OfficerTraitDefinition seatOfPower = data.OfficerTraits.Single(trait =>
                trait.ID == seatOfPowerGrant.TraitID
            );

            Assert.AreEqual(
                -50,
                smuggler
                    .Modifiers.Single(modifier =>
                        modifier.Stat == OfficerTraitStat.PersonnelTravelTime
                    )
                    .Percent
            );
            Assert.AreEqual(
                OfficerTraitModifierScope.Group,
                smuggler
                    .Modifiers.Single(modifier =>
                        modifier.Stat == OfficerTraitStat.PersonnelTravelTime
                    )
                    .Scope
            );
            Assert.AreEqual(
                50,
                seatOfPower
                    .Modifiers.Single(modifier => modifier.Stat == OfficerTraitStat.Leadership)
                    .Percent
            );
            CollectionAssert.Contains(han.Traits, smuggler.ID);
        }

        [TestCase(RuntimePlatform.OSXPlayer, "Game.app/Contents/Resources/Data")]
        [TestCase(RuntimePlatform.OSXPlayer, "Game.app/Contents")]
        [TestCase(RuntimePlatform.LinuxPlayer, "Game_Data")]
        [TestCase(RuntimePlatform.WindowsPlayer, "Game_Data")]
        public void ResolvePlayerContentRootPath_DesktopPlayer_ReturnsDirectoryBesideArtifact(
            RuntimePlatform platform,
            string relativeDataPath
        )
        {
            string playerDirectory = Path.Combine(Path.GetTempPath(), "content-pack-player-layout");
            string dataPath = Path.Combine(playerDirectory, relativeDataPath);

            string contentRoot = ContentPackLoader.ResolvePlayerContentRootPath(dataPath, platform);

            Assert.AreEqual(Path.Combine(playerDirectory, "Content"), contentRoot);
        }

        [Test]
        public void ResolvePlayerContentRootPath_MacBundleLayout_DoesNotDependOnPlatformEnum()
        {
            string playerDirectory = Path.Combine(Path.GetTempPath(), "content-pack-mac-layout");
            string dataPath = Path.Combine(
                playerDirectory,
                "Game.app",
                "Contents",
                "Resources",
                "Data"
            );

            string contentRoot = ContentPackLoader.ResolvePlayerContentRootPath(
                dataPath,
                RuntimePlatform.LinuxPlayer
            );

            Assert.AreEqual(Path.Combine(playerDirectory, "Content"), contentRoot);
        }

        [TestCase("Contents")]
        [TestCase("Contents/Resources/Data")]
        public void ResolvePlayerContentRootPath_NestedHelper_UsesTheHostInstallation(
            string dataSuffix
        )
        {
            string installation = Path.Combine(Path.GetTempPath(), "Content-root-layout");
            string dataPath = Path.Combine(
                installation,
                "Game.app",
                "Contents",
                "Helpers",
                "Editor.app",
                dataSuffix.Replace('/', Path.DirectorySeparatorChar)
            );

            string actual = ContentPackLoader.ResolvePlayerContentRootPath(
                dataPath,
                RuntimePlatform.OSXPlayer
            );

            Assert.AreEqual(Path.Combine(installation, "Content"), actual);
        }

        [Test]
        public void ResolvePlayerContentRootPath_HelperInsideBundledGame_SharesTheExistingResourcesContent()
        {
            string resources = Path.Combine(
                Path.GetTempPath(),
                "Launcher.app",
                "Contents",
                "Resources"
            );
            string dataPath = Path.Combine(
                resources,
                "Game.app",
                "Contents",
                "Helpers",
                "Editor.app",
                "Contents"
            );

            string actual = ContentPackLoader.ResolvePlayerContentRootPath(
                dataPath,
                RuntimePlatform.OSXPlayer
            );

            Assert.AreEqual(Path.Combine(resources, "Content"), actual);
        }

        [TestCase("Contents")]
        [TestCase("Contents/Resources/Data")]
        public void ResolvePlayerContentRootPath_NestedMacPlayerWithUserProfile_UsesSharedInstallation(
            string dataSuffix
        )
        {
            string userProfile = Path.Combine(Path.GetTempPath(), "mac-user-profile");
            string dataPath = Path.Combine(
                Path.GetTempPath(),
                "Rebellion II.app",
                "Contents",
                "Resources",
                "Rebellion2 Game.app",
                dataSuffix.Replace('/', Path.DirectorySeparatorChar)
            );

            string actual = ContentPackLoader.ResolvePlayerContentRootPath(
                dataPath,
                RuntimePlatform.OSXPlayer,
                userProfile
            );

            Assert.AreEqual(
                Path.Combine(
                    userProfile,
                    "Library",
                    "Application Support",
                    "Rebellion 2",
                    "Content"
                ),
                actual
            );
        }

        [Test]
        public void ResolvePlayerContentRootPath_StandaloneMacPlayerWithUserProfile_RemainsBesideBundle()
        {
            string installation = Path.Combine(Path.GetTempPath(), "standalone-mac-player");
            string dataPath = Path.Combine(
                installation,
                "Rebellion2 Game.app",
                "Contents",
                "Resources",
                "Data"
            );

            string actual = ContentPackLoader.ResolvePlayerContentRootPath(
                dataPath,
                RuntimePlatform.OSXPlayer,
                Path.Combine(Path.GetTempPath(), "mac-user-profile")
            );

            Assert.AreEqual(Path.Combine(installation, "Content"), actual);
        }

        [Test]
        public void GetDefaultPackID_CatalogSelection_ReturnsConfiguredPack()
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-catalog-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(contentRoot);
            File.WriteAllText(
                Path.Combine(contentRoot, "catalog.xml"),
                "<ContentCatalog><ActivePackID>default-pack</ActivePackID>"
                    + "<ActiveScenarioID>standard</ActiveScenarioID></ContentCatalog>"
            );
            try
            {
                Assert.AreEqual("default-pack", ContentPackLoader.GetDefaultPackID(contentRoot));
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void DiscoverInstalledPacks_MalformedPack_PreservesIssueWithoutBreakingValidPack()
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-pack-discovery-" + Guid.NewGuid().ToString("N")
            );
            WritePackDefinition(contentRoot, "Valid", "valid-pack", null);
            string brokenPackRoot = Path.Combine(contentRoot, "Packs", "KelMod");
            Directory.CreateDirectory(brokenPackRoot);
            File.WriteAllText(
                Path.Combine(brokenPackRoot, "pack.xml"),
                "<ContentPack><ID>KelMod</ID>"
            );
            try
            {
                InstalledContentPack[] installed = ContentPackLoader
                    .DiscoverInstalledPacks(contentRoot)
                    .ToArray();

                Assert.AreEqual(2, installed.Length);
                InstalledContentPack broken = installed.Single(pack => pack.ID == "KelMod");
                Assert.AreEqual("KelMod", broken.DisplayName);
                Assert.IsNull(broken.Definition);
                Assert.IsNotEmpty(broken.ErrorMessage);
                CollectionAssert.AreEqual(
                    new[] { "valid-pack" },
                    ContentPackLoader.DiscoverPacks(contentRoot).Select(pack => pack.ID).ToArray()
                );
                Assert.DoesNotThrow(() =>
                    ContentPackLoader.DiscoverModResolver(
                        contentRoot,
                        "valid-pack",
                        Array.Empty<string>()
                    )
                );
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void DiscoverPacks_AuthoredPackInMods_IncludesItWithoutTreatingModsAsPacks()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "authored-packs-" + Guid.NewGuid().ToString("N")
            );
            string contentRoot = Path.Combine(directory, "Content");
            WritePackDefinition(contentRoot, "Base", "base", null);
            string authored = Path.Combine(directory, "Mods", "user-pack");
            Directory.CreateDirectory(authored);
            File.WriteAllText(
                Path.Combine(authored, "pack.xml"),
                "<ContentPack><ID>user-pack</ID><BasePackID>base</BasePackID><Version>1.0.0</Version></ContentPack>"
            );
            string mod = Path.Combine(directory, "Mods", "overlay");
            Directory.CreateDirectory(mod);
            File.WriteAllText(
                Path.Combine(mod, "mod.xml"),
                "<ContentModDefinition><ID>overlay</ID></ContentModDefinition>"
            );
            try
            {
                CollectionAssert.AreEquivalent(
                    new[] { "base", "user-pack" },
                    ContentPackLoader.DiscoverPacks(contentRoot).Select(pack => pack.ID)
                );
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [TestCase("legacy")]
        [TestCase("remembered")]
        [TestCase("selected")]
        [TestCase("stillAvailable")]
        [TestCase("higherAuthoredRelease")]
        public void OpenActive_DefaultReleaseReplaced_RecoversOnlyAStaleVersion(string mode)
        {
            WithEmptyInstallation(root =>
            {
                var original = TestPackFixture.Install(root);
                var active = original.Definition;
                string version = active.Version;
                var settings = new UserContentSettings();
                if (mode == "selected")
                    settings.SetActivePack(active.ID, version, original.Scenario.ID);
                settings.SetModLoadOrder(
                    active.ID,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    mode == "legacy" ? null : version
                );
                settings = JsonUtility.FromJson<UserContentSettings>(JsonUtility.ToJson(settings));
                string packFile = Path.Combine(
                    original.ContentRootPath,
                    "Packs",
                    active.ID,
                    "pack.xml"
                );
                string installed = mode == "stillAvailable" ? version : "1.2.3";
                var doc = XDocument.Load(packFile);
                doc.Root.Element("Version").Value = installed;
                doc.Save(packFile);
                var clean = ContentPackLoader.OpenActive(original.ContentRootPath);
                Assert.AreEqual(installed, clean.Definition.Version);
                if (mode == "higherAuthoredRelease")
                {
                    var authored = TestPackFixture.Install(
                        Path.Combine(root, "second-installation")
                    );
                    string mods = ContentFileResolver.ResolveModsRootPath(root);
                    Directory.CreateDirectory(mods);
                    string newer = Path.Combine(mods, "authored-release");
                    Directory.Move(authored.PackRootPath, newer);
                    string manifest = Path.Combine(newer, "pack.xml");
                    var release = XDocument.Load(manifest);
                    release.Root.Element("Version").Value = "2.0.0";
                    release.Save(manifest);
                    Assert.AreEqual("2.0.0", ContentPackLoader.OpenActive(root).Definition.Version);
                }
                string recovery = null;
                var reopened = ContentPackLoader.OpenActive(
                    original.ContentRootPath,
                    settings.ActivePackID,
                    settings.ActiveScenarioID,
                    settings.DisabledModIDs,
                    settings.GetModLoadOrder,
                    message => recovery = message,
                    settings.GetModVersions,
                    settings.GetPackVersion
                );
                Assert.AreEqual(installed, reopened.Definition.Version, recovery);
                Assert.AreEqual(
                    mode is "selected" or "remembered" or "higherAuthoredRelease",
                    recovery != null
                );
                Assert.AreEqual(original.PackRootPath, reopened.PackRootPath);
            });
        }

        [Test]
        public void OpenActive_UpdatedBundledReleaseCollidesWithAuthoredCopy_ReopensBundledPack()
        {
            WithEmptyInstallation(root =>
            {
                ContentPack bundled = TestPackFixture.Install(root);
                string id = bundled.Definition.ID;
                var settings = new UserContentSettings();
                settings.SetActivePack(id, bundled.Definition.Version, bundled.Scenario.ID);

                const string updatedVersion = "1.2.3";
                string bundledManifest = Path.Combine(bundled.PackRootPath, "pack.xml");
                XDocument updated = XDocument.Load(bundledManifest);
                updated.Root.SetElementValue("Version", updatedVersion);
                WriteFile(
                    ContentFileResolver.ResolveModsRootPath(root),
                    "authored-release/pack.xml",
                    updated.ToString()
                );

                List<string> recovery = new();
                var first = ContentPackLoader.OpenActive(
                    root,
                    settings.ActivePackID,
                    settings.ActiveScenarioID,
                    reportRecovery: recovery.Add,
                    getPackVersion: settings.GetPackVersion
                );
                Assert.That(first.Definition.Version, Is.EqualTo(bundled.Definition.Version));
                Assert.That(recovery, Is.Empty);

                updated.Save(bundledManifest);
                for (int startup = 0; startup < 2; startup++)
                {
                    var reopened = ContentPackLoader.OpenActive(
                        root,
                        settings.ActivePackID,
                        settings.ActiveScenarioID,
                        reportRecovery: recovery.Add,
                        getPackVersion: settings.GetPackVersion
                    );

                    Assert.That(reopened.Definition.Version, Is.EqualTo(updatedVersion));
                    Assert.That(reopened.PackRootPath, Is.EqualTo(bundled.PackRootPath));
                    Assert.That(reopened.FileResolver.Mods, Is.Empty);
                    settings.SetPackVersion(id, reopened.Definition.Version);
                }

                Assert.That(recovery, Has.Count.EqualTo(2));
                Assert.That(recovery[1], Does.Contain("same version"));
            });
        }

        [Test]
        public void OpenSaved_BundledReleaseCollidesWithAuthoredCopy_RejectsAmbiguousPack()
        {
            WithEmptyInstallation(root =>
            {
                ContentPack bundled = TestPackFixture.Install(root);
                WriteFile(
                    ContentFileResolver.ResolveModsRootPath(root),
                    "authored-release/pack.xml",
                    File.ReadAllText(Path.Combine(bundled.PackRootPath, "pack.xml"))
                );
                var metadata = new Rebellion.Game.GameMetadata
                {
                    PackID = bundled.Definition.ID,
                    PackVersion = bundled.Definition.Version,
                    ScenarioID = bundled.Scenario.ID,
                    ModIDs = Array.Empty<string>(),
                    ModVersions = Array.Empty<string>(),
                };

                Assert.That(
                    () => ContentPackLoader.OpenSaved(root, metadata),
                    Throws.TypeOf<InvalidDataException>().With.Message.Contains("same version")
                );
            });
        }

        [Test]
        public void OpenActive_InvalidAppliedRules_RecoversToTheCleanPack()
        {
            string directory = Path.Combine(Path.GetTempPath(), "startup-mod-" + Guid.NewGuid());
            try
            {
                ContentPack original = TestPackFixture.Install(Path.Combine(directory, "Content"));
                string mod = Path.Combine(directory, "Mods", "invalid-rules");
                string rules = Path.Combine(mod, "Content", "Application", "Rules");
                Directory.CreateDirectory(rules);
                File.WriteAllText(
                    Path.Combine(mod, "mod.xml"),
                    "<ContentModDefinition><ID>invalid-rules</ID><Version>1.0.0</Version>"
                        + "<DisplayName>Invalid rules</DisplayName>"
                        + $"<BasePackID>{original.Definition.ID}</BasePackID>"
                        + $"<BasePackVersion>{original.Definition.Version}</BasePackVersion></ContentModDefinition>"
                );
                File.WriteAllText(
                    Path.Combine(rules, "game.xml"),
                    "<GameConfig Inherit='true'><Combat><Bombardment>"
                        + "<StrikeRollMinimum>3</StrikeRollMinimum><StrikeRollMaximum>2</StrikeRollMaximum>"
                        + "</Bombardment></Combat></GameConfig>"
                );
                string recovery = null;

                ContentPack recovered = ContentPackLoader.OpenActive(
                    original.ContentRootPath,
                    original.Definition.ID,
                    original.Scenario.ID,
                    getModLoadOrder: _ => new[] { "invalid-rules" },
                    reportRecovery: message => recovery = message,
                    getModVersions: _ => new[] { "1.0.0" }
                );

                Assert.That(recovered.FileResolver.Mods, Is.Empty);
                Assert.That(recovered.Definition.ID, Is.EqualTo(original.Definition.ID));
                Assert.That(recovery, Does.Contain("strike roll minimum must not exceed"));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void CreatePackResolver_AuthoredPackInMods_UsesLocalOverridesAndInheritedFiles()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "authored-packs-" + Guid.NewGuid().ToString("N")
            );
            string contentRoot = Path.Combine(directory, "Content");
            string baseRoot = WritePackDefinition(contentRoot, "Base", "base", null);
            string authored = Path.Combine(directory, "Mods", "user-pack");
            Directory.CreateDirectory(authored);
            File.WriteAllText(
                Path.Combine(authored, "pack.xml"),
                "<ContentPack><ID>user-pack</ID><BasePackID>base</BasePackID><Version>1.0.0</Version></ContentPack>"
            );
            string inherited = WriteFile(baseRoot, "Data/ships.xml", "base ships");
            WriteFile(baseRoot, "Data/officers.xml", "base officers");
            string overridden = WriteFile(authored, "Data/officers.xml", "edited officers");
            try
            {
                ContentFileResolver resolver = ContentPackLoader.CreatePackResolver(
                    contentRoot,
                    "user-pack"
                );
                Assert.AreEqual(inherited, resolver.ResolveFile("Pack/Data/ships.xml"));
                Assert.AreEqual(overridden, resolver.ResolveFile("Pack/Data/officers.xml"));
                Assert.AreEqual(
                    "base officers",
                    File.ReadAllText(Path.Combine(baseRoot, "Data", "officers.xml"))
                );
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [TestCase(true, "Original")]
        [TestCase(false, null)]
        public void DiscoverCompatibleMods_InstalledUpdate_OnlyOffersTheBoundRelease(
            bool retained,
            string expectedName
        )
        {
            WithEmptyInstallation(contentRoot =>
            {
                WritePackDefinition(contentRoot, "Base", "base", null);
                string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
                const string manifest =
                    "<ContentPackage Type='Mod'><ID>helper</ID><DisplayName>Original</DisplayName>"
                    + "<Version>1.0.0</Version><BasePackID>base</BasePackID>"
                    + "<BasePackVersion>1.0.0</BasePackVersion></ContentPackage>";
                if (retained)
                    WriteFile(Path.Combine(mods, ".versions", "old"), "pack.xml", manifest);
                WriteFile(
                    Path.Combine(mods, "current"),
                    "pack.xml",
                    manifest.Replace("Original", "Updated").Replace("<Version>1", "<Version>2")
                );
                var bindings = new ContentModBindings(
                    new Dictionary<string, string> { { "helper", "1.0.0" } },
                    null
                );

                var choices = ContentPackLoader.DiscoverCompatibleMods(
                    contentRoot,
                    "base",
                    workingBindings: bindings
                );

                Assert.That(choices.SingleOrDefault()?.DisplayName, Is.EqualTo(expectedName));
            });
        }

        [TestCase("alpha", "bravo")]
        [TestCase("FFFFFFFFFFFFFFFFFFFFFFFF", "000000000000000000000000")]
        public void CreateModFolderResolver_IndependentOverrides_BreaksTiesByModID(
            string alphaFolder,
            string bravoFolder
        )
        {
            WithEmptyInstallation(contentRoot =>
            {
                const string asset = "Pack/shared.txt";
                const string release =
                    "<Version>1.0.0</Version><BasePackID>base</BasePackID><BasePackVersion>1.0.0</BasePackVersion>";
                WritePackDefinition(contentRoot, "Base", "base", null);
                string modsRoot = ContentFileResolver.ResolveModsRootPath(contentRoot);
                foreach (
                    var (folder, id) in new[] { (alphaFolder, "alpha"), (bravoFolder, "bravo") }
                )
                {
                    string root = Path.Combine(modsRoot, folder);
                    WriteFile(
                        root,
                        "pack.xml",
                        $"<ContentPackage Type='Mod'><ID>{id}</ID><DisplayName>{id}</DisplayName>{release}</ContentPackage>"
                    );
                    WriteFile(root, "Content/" + asset, id);
                }

                string projectRoot = Path.Combine(modsRoot, "working");
                WriteFile(
                    projectRoot,
                    "pack.xml",
                    "<ContentPackage Type='Mod'><ID>working</ID><DisplayName>Working</DisplayName>"
                        + release
                        + "<Requires><Mod><ID>bravo</ID></Mod><Mod><ID>alpha</ID></Mod></Requires></ContentPackage>"
                );
                ContentFileResolver resolver = ContentPackLoader.CreateModFolderResolver(
                    contentRoot,
                    projectRoot,
                    ContentFileResolver.ReadValidatedMod(projectRoot)
                );

                Assert.That(File.ReadAllText(resolver.ResolveFile(asset)), Is.EqualTo("bravo"));
            });
        }

        [TestCase(null)]
        [TestCase("1.0.7")]
        public void CreatePackResolver_EmptyInstallation_ReportsRecoverableMissingPack(
            string version
        )
        {
            WithEmptyInstallation(contentRoot =>
            {
                var failure = Assert.Throws<ContentPackNotFoundException>(() =>
                    ContentPackLoader.CreatePackResolver(contentRoot, "missing", version)
                );

                Assert.That(failure.PackID, Is.EqualTo("missing"));
                Assert.That(failure.RequiredVersion, Is.EqualTo(version));
                Assert.That(failure.DiagnosticDetails, Does.Contain(contentRoot));
            });
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void CreateFolderResolver_RecordedParent_UsesTheRecordedReleaseUnlessParentChanges(
            bool changeParent,
            bool installed
        )
        {
            WithEmptyInstallation(contentRoot =>
            {
                string older = WritePackDefinition(contentRoot, "BaseOld", "base", null);
                WritePackRelease(contentRoot, "BaseNew", "base", null, "2.0.0");
                string other = WritePackDefinition(contentRoot, "Other", "other", null);
                string child = WritePackDefinition(contentRoot, "Child", "child", "base");
                var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(child, "pack.xml")
                );
                new ContentInstallationRegistry
                {
                    PackBindings = new[]
                    {
                        new ContentPackBinding
                        {
                            ID = "child",
                            Version = "1.0.0",
                            Parents = new[]
                            {
                                new ContentPackDependency { ID = "base", Version = "1.0.0" },
                            },
                        },
                    },
                }.Write(contentRoot);
                if (changeParent)
                    definition.BasePackID = "other";

                ContentDefinitionSerializer.Serialize(Path.Combine(child, "pack.xml"), definition);
                var resolver = installed
                    ? ContentPackLoader.CreatePackResolver(contentRoot, "child")
                    : ContentPackLoader.CreateFolderResolver(contentRoot, child, definition);

                Assert.That(
                    resolver.PackRootPaths,
                    Is.EqualTo(new[] { child, changeParent ? other : older })
                );
                if (!changeParent)
                    Assert.That(
                        resolver.PackRootPaths,
                        Is.EqualTo(
                            ContentPackLoader.CreatePackResolver(contentRoot, "child").PackRootPaths
                        )
                    );
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreateFolderResolver_EmptyInstallation_ReportsKnownParentVersion(
            bool explicitVersion
        )
        {
            WithEmptyInstallation(contentRoot =>
            {
                var definition = new ContentPackDefinition
                {
                    ID = "child",
                    Version = "1.0.0",
                    BasePackID = "parent",
                };
                if (explicitVersion)
                    definition.InheritedPacks = new()
                    {
                        new ContentPackDependency { ID = "parent", Version = "1.0.7" },
                    };

                var failure = Assert.Throws<ContentPackNotFoundException>(() =>
                    ContentPackLoader.CreateFolderResolver(
                        contentRoot,
                        Path.Combine(contentRoot, "Draft"),
                        definition
                    )
                );

                Assert.That(failure.PackID, Is.EqualTo("parent"));
                Assert.That(failure.RequiredVersion, Is.EqualTo(explicitVersion ? "1.0.7" : null));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CreatePackResolver_ExplicitChain_OverridesImplicitAncestorBinding(
            bool workingFolder
        )
        {
            WithEmptyInstallation(contentRoot =>
            {
                string grandparent = WritePackDefinition(
                    contentRoot,
                    "GrandparentOld",
                    "grandparent",
                    null
                );
                WritePackRelease(contentRoot, "GrandparentNew", "grandparent", null, "2.0.0");
                string parent = WritePackDefinition(contentRoot, "Parent", "parent", "grandparent");
                string child = WritePackDefinition(contentRoot, "Child", "child", "parent");
                var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(child, "pack.xml")
                );
                definition.InheritedPacks = new()
                {
                    new ContentPackDependency { ID = "parent", Version = "1.0.0" },
                    new ContentPackDependency { ID = "grandparent", Version = "1.0.0" },
                };
                ContentDefinitionSerializer.Serialize(Path.Combine(child, "pack.xml"), definition);
                new ContentInstallationRegistry
                {
                    PackBindings = new[]
                    {
                        new ContentPackBinding
                        {
                            ID = "parent",
                            Version = "1.0.0",
                            Parents = new[]
                            {
                                new ContentPackDependency { ID = "grandparent", Version = "2.0.0" },
                            },
                        },
                    },
                }.Write(contentRoot);

                var resolver = workingFolder
                    ? ContentPackLoader.CreateFolderResolver(contentRoot, child, definition)
                    : ContentPackLoader.CreatePackResolver(contentRoot, "child");

                Assert.That(
                    resolver.PackRootPaths,
                    Is.EqualTo(new[] { child, parent, grandparent })
                );
            });
        }

        [Test]
        public void CreatePackResolver_ExplicitParentDisagreesWithChild_RejectsTheConflictingChain()
        {
            WithEmptyInstallation(contentRoot =>
            {
                WritePackDefinition(contentRoot, "GrandparentOld", "grandparent", null);
                WritePackRelease(contentRoot, "GrandparentNew", "grandparent", null, "2.0.0");
                string parent = WritePackDefinition(contentRoot, "Parent", "parent", "grandparent");
                string child = WritePackDefinition(contentRoot, "Child", "child", "parent");
                var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    Path.Combine(child, "pack.xml")
                );
                definition.InheritedPacks = new()
                {
                    new ContentPackDependency { ID = "parent", Version = "1.0.0" },
                    new ContentPackDependency { ID = "grandparent", Version = "1.0.0" },
                };
                ContentDefinitionSerializer.Serialize(Path.Combine(child, "pack.xml"), definition);
                var parentDefinition =
                    ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                        Path.Combine(parent, "pack.xml")
                    );
                parentDefinition.InheritedPacks = new()
                {
                    new ContentPackDependency { ID = "grandparent", Version = "2.0.0" },
                };
                ContentDefinitionSerializer.Serialize(
                    Path.Combine(parent, "pack.xml"),
                    parentDefinition
                );

                Assert.That(
                    () => ContentPackLoader.CreatePackResolver(contentRoot, "child"),
                    Throws.InstanceOf<InvalidDataException>().With.Message.Contains("disagrees")
                );
            });
        }

        [Test]
        public void CreatePackResolver_PublishedGrandparentVersion_UsesRetainedRelease()
        {
            string directory = Path.Combine(Path.GetTempPath(), "pinned-packs-" + Guid.NewGuid());
            string contentRoot = Path.Combine(directory, "Content");
            string grandparent = WritePackDefinition(
                contentRoot,
                "Grandparent",
                "grandparent",
                null
            );
            string parent = WritePackDefinition(contentRoot, "Parent", "parent", "grandparent");
            string child = WritePackDefinition(contentRoot, "Child", "child", "parent");
            var manifest = XDocument.Load(Path.Combine(child, "pack.xml"));
            manifest.Root.Add(
                XElement.Parse(
                    "<InheritedPacks><Pack ID='parent' Version='1.0.0'/>"
                        + "<Pack ID='grandparent' Version='1.0.0'/></InheritedPacks>"
                )
            );
            manifest.Save(Path.Combine(child, "pack.xml"));
            string retained = Path.Combine(directory, "Mods", ".versions", "grandparent-1.0.0");
            Directory.CreateDirectory(Path.GetDirectoryName(retained));
            Directory.Move(grandparent, retained);
            WritePackDefinition(contentRoot, "Grandparent", "grandparent", null);
            string update = Path.Combine(grandparent, "pack.xml");
            var updatedManifest = XDocument.Load(update);
            updatedManifest.Root.SetElementValue("Version", "1.1.0");
            updatedManifest.Save(update);
            string original = WriteFile(retained, "Data/ships.xml", "old ships");
            WriteFile(grandparent, "Data/ships.xml", "new ships");
            try
            {
                ContentFileResolver resolver = ContentPackLoader.CreatePackResolver(
                    contentRoot,
                    "child"
                );

                Assert.That(resolver.PackRootPaths, Is.EqualTo(new[] { child, parent, retained }));
                Assert.That(resolver.ResolveFile("Pack/Data/ships.xml"), Is.EqualTo(original));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void CreatePackResolver_DuplicatePackInMods_RejectsTheAmbiguousIdentity()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "authored-packs-" + Guid.NewGuid().ToString("N")
            );
            string contentRoot = Path.Combine(directory, "Content");
            WritePackDefinition(contentRoot, "Base", "base", null);
            string authored = Path.Combine(directory, "Mods", "duplicate");
            Directory.CreateDirectory(authored);
            File.WriteAllText(
                Path.Combine(authored, "pack.xml"),
                "<ContentPack><ID>base</ID><Version>1.0.0</Version></ContentPack>"
            );
            try
            {
                Assert.Throws<InvalidDataException>(() =>
                    ContentPackLoader.CreatePackResolver(contentRoot, "base")
                );
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void DiscoverPacks_MalformedAuthoredDraft_KeepsInstalledChoicesAvailable()
        {
            WithMalformedDraft(contentRoot =>
                CollectionAssert.AreEqual(
                    new[] { "base" },
                    ContentPackLoader.DiscoverPacks(contentRoot).Select(pack => pack.ID)
                )
            );
        }

        [Test]
        public void CreatePackResolver_MalformedUnrelatedDraft_StillResolvesInstalledContent()
        {
            WithMalformedDraft(contentRoot =>
                Assert.IsTrue(
                    Directory.Exists(
                        ContentPackLoader.CreatePackResolver(contentRoot, "base").PackRootPath
                    )
                )
            );
        }

        [Test]
        public void CreatePackResolver_MissingPack_ShowsConciseMessageAndKeepsDetailedDiagnostics()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string installed = WritePackDefinition(root, "Classic", "classic", null);
            try
            {
                var failure = Assert.Throws<ContentPackNotFoundException>(() =>
                    ContentPackLoader.CreatePackResolver(root, "fotg")
                );

                Assert.That(
                    failure.Message,
                    Is.EqualTo("Game pack 'fotg' couldn't be found in this installation.")
                );
                Assert.That(failure.PackID, Is.EqualTo("fotg"));
                Assert.That(failure.RequiredVersion, Is.Null);
                Assert.That(
                    failure.DiagnosticDetails,
                    Does.Contain(root)
                        .And.Contain(Path.Combine(installed, "pack.xml"))
                        .And.Contain("declares 'classic'")
                );
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void CreatePackResolver_MissingRequiredRelease_IdentifiesTheVersionWithoutExposingPaths()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            WritePackDefinition(root, "Installed", "example", null);
            try
            {
                var failure = Assert.Throws<ContentPackNotFoundException>(() =>
                    ContentPackLoader.CreatePackResolver(root, "example", "2.0.0")
                );

                Assert.That(
                    failure.Message,
                    Is.EqualTo(
                        "Game pack 'example' version '2.0.0' couldn't be found in this installation."
                    )
                );
                Assert.That(failure.RequiredVersion, Is.EqualTo("2.0.0"));
                Assert.That(
                    failure.DiagnosticDetails,
                    Does.Contain(root).And.Contain("version '1.0.0'")
                );
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void CreatePackResolver_MalformedRequiredDefinition_ReportsPathAndReadFailure()
        {
            string contentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string packRoot = WritePackDefinition(contentRoot, "Base", "base", null);
            string definitionPath = Path.Combine(packRoot, "pack.xml");
            File.WriteAllText(definitionPath, "<ContentPack>");
            try
            {
                InvalidOperationException readFailure = Assert.Throws<InvalidOperationException>(
                    () =>
                        ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                            definitionPath
                        )
                );

                ContentPackNotFoundException failure = Assert.Throws<ContentPackNotFoundException>(
                    () =>
                        ContentPackLoader.CreatePackResolver(contentRoot, "base")
                );

                StringAssert.Contains(definitionPath, failure.DiagnosticDetails);
                StringAssert.Contains(
                    readFailure.GetBaseException().Message,
                    failure.DiagnosticDetails
                );
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [TestCase("BASE")]
        [TestCase(" base ")]
        public void CreatePackResolver_MismatchedIdentity_ReportsDeclaredIdentity(string declaredID)
        {
            string contentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string packRoot = WritePackDefinition(contentRoot, "Base", declaredID, null);
            try
            {
                ContentPackNotFoundException failure = Assert.Throws<ContentPackNotFoundException>(
                    () =>
                        ContentPackLoader.CreatePackResolver(contentRoot, "base")
                );

                StringAssert.Contains($"declares '{declaredID}'", failure.DiagnosticDetails);
                StringAssert.Contains(
                    Path.Combine(packRoot, "pack.xml"),
                    failure.DiagnosticDetails
                );
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void CreatePackResolver_MissingDefinition_ReportsContentRoot()
        {
            string contentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string packRoot = WritePackDefinition(contentRoot, "Base", "base", null);
            File.Delete(Path.Combine(packRoot, "pack.xml"));
            try
            {
                ContentPackNotFoundException failure = Assert.Throws<ContentPackNotFoundException>(
                    () =>
                        ContentPackLoader.CreatePackResolver(contentRoot, "base")
                );

                StringAssert.Contains(contentRoot, failure.DiagnosticDetails);
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void DiscoverModResolver_DerivedPackMissingFile_UsesBasePackFile()
        {
            string contentRoot = CreateDerivedPackFixture(
                out string basePackRoot,
                out string derivedPackRoot
            );
            try
            {
                string inheritedFile = WriteFile(basePackRoot, "Data/ships.xml", "base");

                ContentFileResolver resolver = ContentPackLoader.DiscoverModResolver(
                    contentRoot,
                    "derived-pack",
                    Array.Empty<string>()
                );

                Assert.AreEqual(inheritedFile, resolver.ResolveFile("Pack/Data/ships.xml"));
                Assert.AreEqual(derivedPackRoot, resolver.PackRootPath);
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void DiscoverModResolver_PackInheritanceCycle_ThrowsInvalidDataException()
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-pack-inheritance-" + Guid.NewGuid().ToString("N")
            );
            WritePackDefinition(contentRoot, "First", "first-pack", "second-pack");
            WritePackDefinition(contentRoot, "Second", "second-pack", "first-pack");
            try
            {
                Assert.Throws<InvalidDataException>(() =>
                    ContentPackLoader.DiscoverModResolver(
                        contentRoot,
                        "first-pack",
                        Array.Empty<string>()
                    )
                );
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void TryDiscoverModResolver_PackInheritanceCycle_ReturnsContentError()
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-pack-safe-discovery-" + Guid.NewGuid().ToString("N")
            );
            WritePackDefinition(contentRoot, "First", "first-pack", "second-pack");
            WritePackDefinition(contentRoot, "Second", "second-pack", "first-pack");
            try
            {
                bool discovered = ContentPackLoader.TryDiscoverModResolver(
                    contentRoot,
                    "first-pack",
                    Array.Empty<string>(),
                    out ContentFileResolver resolver,
                    out string errorMessage
                );

                Assert.IsFalse(discovered);
                Assert.IsNull(resolver);
                StringAssert.Contains("cycle", errorMessage);
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void DiscoverModResolver_PackWithoutVersion_ThrowsInvalidDataException()
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-pack-version-" + Guid.NewGuid().ToString("N")
            );
            WritePackDefinition(contentRoot, "Pack", "pack", null, version: null);
            try
            {
                Assert.Throws<InvalidDataException>(() =>
                    ContentPackLoader.DiscoverModResolver(
                        contentRoot,
                        "pack",
                        Array.Empty<string>()
                    )
                );
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void LoadGameConfig_NoPackOverridePath_UsesApplicationDefaults()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureCompleteDefaultsXml,
                packOverrideXml: null
            );

            Assert.AreEqual(5, config.Movement.DistanceDivisor);
            Assert.AreEqual(1, config.Research.BaseResearchPoints);
        }

        [Test]
        public void LoadGameConfig_PackOverrideLeaf_ReplacesDefaultValue()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureCompleteDefaultsXml,
                "<GameConfig><Movement><DistanceDivisor>2.5</DistanceDivisor></Movement></GameConfig>"
            );

            Assert.AreEqual(2.5, config.Movement.DistanceDivisor);
            Assert.AreEqual(1, config.Research.BaseResearchPoints);
        }

        [Test]
        public void LoadGameConfig_PackSettingOverlay_InheritsApplicationDefaults()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureCompleteDefaultsXml,
                "<GameConfig Inherit='true'><Movement><DistanceDivisor>2.5</DistanceDivisor></Movement></GameConfig>"
            );

            Assert.AreEqual(2.5, config.Movement.DistanceDivisor);
            Assert.AreEqual(1, config.Research.BaseResearchPoints);
        }

        [Test]
        public void LoadGameConfig_PackSuppliesSectionMissingFromDefaults_MergesIntoDefaults()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureDefaultsXml,
                "<GameConfig><Research><BaseResearchPoints>3</BaseResearchPoints></Research></GameConfig>"
            );

            Assert.AreEqual(5, config.Movement.DistanceDivisor);
            Assert.AreEqual(3, config.Research.BaseResearchPoints);
        }

        [Test]
        public void LoadGameConfig_MergedDocumentMissingRequiredElement_RejectsDocument()
        {
            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadGameConfigFromFixture(_fixtureDefaultsXml, packOverrideXml: null)
            );
        }

        [Test]
        public void LoadGameConfig_UnknownOverrideElement_RejectsDocument()
        {
            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadGameConfigFromFixture(
                    _fixtureCompleteDefaultsXml,
                    "<GameConfig><Bogus>1</Bogus></GameConfig>"
                )
            );
        }

        [TestCase("Production", "ScrapRefundDivisor", 0)]
        [TestCase("AI", "TickInterval", 0)]
        [TestCase("AI.Garrison", "ResourceFacilitiesPerGarrison", 0)]
        [TestCase("Combat.PlanetaryAssault", "GeneralLeadershipDivisor", 0)]
        [TestCase("Combat.PlanetaryAssault", "DefenseFireDivisor", 0)]
        [TestCase("Combat.Bombardment", "AttackerLeadershipDivisor", 0)]
        [TestCase("Combat.Bombardment", "DefenderLeadershipDivisor", 0)]
        [TestCase("Uprising", "MissionLeadershipDivisor", 0)]
        [TestCase("Uprising", "DiceRange", -2)]
        [TestCase("Research", "RefreshIntervalSpread", -2)]
        [Category("RequiresMedia")]
        public void LoadGameConfig_InvalidRuleOverride_RejectsDocument(
            string section,
            string member,
            int value
        )
        {
            XElement config = new XElement("GameConfig");
            XElement container = config;
            foreach (string name in section.Split('.'))
            {
                XElement child = new XElement(name);
                container.Add(child);
                container = child;
            }
            container.SetElementValue(member, value);

            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadApplicationGameConfig(config.ToString())
            );
        }

        [TestCase(10, 5)]
        [TestCase(0, int.MaxValue)]
        [Category("RequiresMedia")]
        public void LoadGameConfig_InvalidBombardmentRange_RejectsDocument(int minimum, int maximum)
        {
            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                LoadApplicationGameConfig(
                    $"<GameConfig><Combat><Bombardment><StrikeRollMinimum>{minimum}</StrikeRollMinimum><StrikeRollMaximum>{maximum}</StrikeRollMaximum></Bombardment></Combat></GameConfig>"
                )
            );

            StringAssert.Contains("Combat / Bombardment", error.Message);
        }

        [Test]
        [Category("RequiresMedia")]
        public void LoadGameConfig_InheritedBombardmentBound_RejectsInvertedOverride()
        {
            Assert.Throws<InvalidDataException>(() =>
                LoadApplicationGameConfig(
                    "<GameConfig><Combat><Bombardment><StrikeRollMaximum>0</StrikeRollMaximum></Bombardment></Combat></GameConfig>"
                )
            );
        }

        [TestCase(0, 0)]
        [TestCase(5, 5)]
        [TestCase(1, 10)]
        [TestCase(int.MaxValue - 1, int.MaxValue - 1)]
        [Category("RequiresMedia")]
        public void LoadGameConfig_ValidBombardmentRange_PreservesValues(int minimum, int maximum)
        {
            GameConfig config = LoadApplicationGameConfig(
                $"<GameConfig><Combat><Bombardment><StrikeRollMinimum>{minimum}</StrikeRollMinimum><StrikeRollMaximum>{maximum}</StrikeRollMaximum></Bombardment></Combat></GameConfig>"
            );

            Assert.AreEqual(minimum, config.Combat.Bombardment.StrikeRollMinimum);
            Assert.AreEqual(maximum, config.Combat.Bombardment.StrikeRollMaximum);
        }

        [Test]
        public void LoadGameConfig_FixtureMissionExecutionSpeedIncrease_DeserializesValue()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureDifficultyDefaultsXml,
                packOverrideXml: null
            );

            Assert.AreEqual(
                37,
                config.DifficultyModifiers[GameDifficulty.Hard].MissionExecutionSpeedIncreasePercent
            );
        }

        [Test]
        public void LoadGameConfig_FixtureDetectionRatingMultiplier_DeserializesValue()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureDifficultyDefaultsXml,
                packOverrideXml: null
            );

            Assert.AreEqual(
                1.375,
                config.DifficultyModifiers[GameDifficulty.Hard].DetectionRatingMultiplier
            );
        }

        [Test]
        public void LoadGameConfig_FixtureMaintenanceCapacityPercent_DeserializesValue()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureDifficultyDefaultsXml,
                packOverrideXml: null
            );

            Assert.AreEqual(
                150,
                config.DifficultyModifiers[GameDifficulty.Hard].MaintenanceCapacityPercent
            );
        }

        [Test]
        public void LoadGameConfig_RemovedOptionalDefaults_DoesNotRestoreTheRemovedMember()
        {
            GameConfig config = LoadGameConfigFromFixture(
                _fixtureDifficultyDefaultsXml,
                "<GameConfig Inherit='true'><DifficultyModifiers Remove='true'/></GameConfig>"
            );
            Assert.IsEmpty(config.DifficultyModifiers);
        }

        [Test]
        [Category("RequiresMedia")]
        public void LoadGameConfig_BattleSupportWeightOverride_PreservesOtherDifficulties()
        {
            GameConfig config = LoadApplicationGameConfig(
                "<GameConfig Inherit='true'><SupportShift><BattleSupport>"
                    + "<AILeadingGapScaleByDifficulty><Entry><Key>Easy</Key><Value>321</Value>"
                    + "</Entry></AILeadingGapScaleByDifficulty></BattleSupport></SupportShift></GameConfig>"
            );

            GameConfig.SpaceCombatSupportConfig support = config.SupportShift.BattleSupport;
            Assert.AreEqual(3, support.AILeadingGapScaleByDifficulty.Count);
            Assert.AreEqual(321, support.AILeadingGapScaleByDifficulty[GameDifficulty.Easy]);
            Assert.AreEqual(150, support.AILeadingGapScaleByDifficulty[GameDifficulty.Medium]);
            Assert.AreEqual(100, support.AILeadingGapScaleByDifficulty[GameDifficulty.Hard]);
            Assert.AreEqual(400, support.HumanLeadingGapScale);
            Assert.AreEqual(10, support.Divisor);
            Assert.AreEqual(0, support.TrailingFlat);
        }

        [TestCase("Divisor")]
        [TestCase("LeadingFlat")]
        [TestCase("HumanLeadingGapScale")]
        [TestCase("SupportThreshold")]
        [Category("RequiresMedia")]
        public void LoadGameConfig_RemovedRequiredBattleSupportInput_RejectsMergedDocument(
            string member
        )
        {
            XElement overlay = new(
                "GameConfig",
                new XAttribute("Inherit", true),
                new XElement(
                    "SupportShift",
                    new XElement(
                        "BattleSupport",
                        new XElement(member, new XAttribute("Remove", true))
                    )
                )
            );

            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadApplicationGameConfig(overlay.ToString())
            );
        }

        [TestCase("0")]
        [TestCase("Unknown")]
        [Category("RequiresMedia")]
        public void LoadGameConfig_UnsupportedBattleSupportDifficulty_RejectsMergedDocument(
            string difficulty
        )
        {
            string application = Path.Combine(TestContent.Pack.ContentRootPath, "Application");
            XElement defaults = XElement.Load(Path.Combine(application, "Rules", "game.xml"));
            defaults
                .Element("SupportShift")
                .Element("BattleSupport")
                .Element("AILeadingGapScaleByDifficulty")
                .Elements("Entry")
                .First()
                .Element("Key")
                .Value = difficulty;

            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadGameConfigFromFixture(
                    defaults.ToString(),
                    null,
                    File.ReadAllText(Path.Combine(application, "Schemas", "game-config.xsd"))
                )
            );
        }

        [Test]
        [Category("RequiresMedia")]
        public void LoadGameConfig_DuplicateBattleSupportDifficulty_RejectsDocument()
        {
            string application = Path.Combine(TestContent.Pack.ContentRootPath, "Application");
            XElement defaults = XElement.Load(Path.Combine(application, "Rules", "game.xml"));
            XElement[] entries = defaults
                .Element("SupportShift")
                .Element("BattleSupport")
                .Element("AILeadingGapScaleByDifficulty")
                .Elements("Entry")
                .ToArray();
            entries[1].Element("Key").Value = entries[0].Element("Key").Value;

            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadGameConfigFromFixture(
                    defaults.ToString(),
                    null,
                    File.ReadAllText(Path.Combine(application, "Schemas", "game-config.xsd"))
                )
            );
        }

        [Test]
        [Category("RequiresMedia")]
        public void LoadGameConfig_ZeroBattleSupportDivisor_RejectsMergedDocument()
        {
            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadApplicationGameConfig(
                    "<GameConfig Inherit='true'><SupportShift><BattleSupport><Divisor>0</Divisor>"
                        + "</BattleSupport></SupportShift></GameConfig>"
                )
            );
        }

        [Test]
        [Category("RequiresMedia")]
        public void LoadGameConfig_RemovedBattleSupportDifficulty_RejectsMergedDocument()
        {
            Assert.Throws<XmlSchemaValidationException>(() =>
                LoadApplicationGameConfig(
                    "<GameConfig Inherit='true'><SupportShift><BattleSupport><AILeadingGapScaleByDifficulty>"
                        + "<Entry Remove='true'><Key>Easy</Key></Entry></AILeadingGapScaleByDifficulty>"
                        + "</BattleSupport></SupportShift></GameConfig>"
                )
            );
        }

        /// <summary>
        /// Loads an override against the application's complete rules and schema.
        /// </summary>
        /// <param name="packOverrideXml">The pack's sparse rule overrides.</param>
        /// <returns>The validated merged rules.</returns>
        private static GameConfig LoadApplicationGameConfig(string packOverrideXml)
        {
            string application = Path.Combine(TestContent.Pack.ContentRootPath, "Application");
            return LoadGameConfigFromFixture(
                File.ReadAllText(Path.Combine(application, "Rules", "game.xml")),
                packOverrideXml,
                File.ReadAllText(Path.Combine(application, "Schemas", "game-config.xsd"))
            );
        }

        /// <summary>
        /// Loads game config from fixture.
        /// </summary>
        /// <param name="applicationDefaultsXml">The application defaults xml.</param>
        /// <param name="packOverrideXml">The pack override xml.</param>
        /// <param name="schemaXml">The schema used to validate the merged rules.</param>
        /// <returns>The loaded game config from fixture.</returns>
        private static GameConfig LoadGameConfigFromFixture(
            string applicationDefaultsXml,
            string packOverrideXml,
            string schemaXml = _fixtureSchemaXml
        )
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-pack-loader-config-" + Guid.NewGuid().ToString("N")
            );
            try
            {
                string rulesRoot = Path.Combine(contentRoot, "Application", "Rules");
                string schemasRoot = Path.Combine(contentRoot, "Application", "Schemas");
                string packRoot = Path.Combine(contentRoot, "Packs", "Fixture");
                Directory.CreateDirectory(rulesRoot);
                Directory.CreateDirectory(schemasRoot);
                Directory.CreateDirectory(Path.Combine(packRoot, "Rules"));
                File.WriteAllText(Path.Combine(rulesRoot, "game.xml"), applicationDefaultsXml);
                File.WriteAllText(Path.Combine(schemasRoot, "game-config.xsd"), schemaXml);
                string packOverridePath = null;
                if (packOverrideXml != null)
                {
                    packOverridePath = "Rules/game.xml";
                    File.WriteAllText(Path.Combine(packRoot, "Rules", "game.xml"), packOverrideXml);
                }

                return ContentPackLoader.LoadGameConfig(contentRoot, packRoot, packOverridePath);
            }
            finally
            {
                if (Directory.Exists(contentRoot))
                    Directory.Delete(contentRoot, true);
            }
        }

        [TestCase("Application/Rules/game.xml")]
        [TestCase("Application/Schemas/game-config.xsd")]
        [TestCase("Pack/Shared/Data/game-events.xml")]
        [TestCase("Pack/Factions/Empire/Data/capital-ships.xml")]
        [TestCase("Pack/Scenarios/Standard/scenario.xml")]
        [TestCase("Pack/pack.xml")]
        public void OpenExact_ClientOnlyGameplayOverride_RejectsContent(string address)
        {
            WithClientOnlyMod(
                (pack, root) =>
                {
                    WriteFile(root, address, "forbidden");

                    Assert.Throws<InvalidDataException>(() =>
                        ContentPackLoader.OpenExact(
                            pack.ContentRootPath,
                            pack.Definition.ID,
                            pack.Scenario.ID,
                            null
                        )
                    );
                }
            );
        }

        [TestCase("Pack/image.png")]
        [TestCase("Application/sound.ogg")]
        [TestCase("Pack/movie.mp4")]
        [TestCase("Pack/model.glb")]
        public void OpenExact_ClientOnlyMedia_ResolvesLocalAsset(string address)
        {
            WithClientOnlyMod(
                (pack, root) =>
                {
                    string localFile = WriteFile(root, address, "local");

                    ContentPack local = ContentPackLoader.OpenExact(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Scenario.ID,
                        null
                    );

                    Assert.That(local.FileResolver.ResolveFile(address), Is.EqualTo(localFile));
                    Assert.That(local.CreateDefaultGameSummary().ModIDs, Is.Empty);
                }
            );
        }

        [Test]
        public void OpenExact_UnknownCapitalShipField_LoadsTheShip()
        {
            WithEmptyInstallation(contentRoot =>
            {
                const string shipID = "CSAL001";
                ContentPack fixture = TestPackFixture.Install(contentRoot);
                int shieldCapacity = fixture
                    .GameData.CapitalShips.Single(ship => ship.TypeID == shipID)
                    .MaxShieldStrength;
                string shipPath = Path.Combine(
                    fixture.PackRootPath,
                    "Factions/Alliance/Data/capital-ships.xml"
                );
                XDocument catalog = XDocument.Load(shipPath);
                catalog
                    .Root.Elements(nameof(CapitalShip))
                    .Single(ship => (string)ship.Element("TypeID") == shipID)
                    .AddFirst(new XElement("MaxShieldStrength", 999));
                catalog.Save(shipPath);

                ContentPack pack = ContentPackLoader.OpenExact(
                    contentRoot,
                    fixture.Definition.ID,
                    fixture.Scenario.ID,
                    null
                );

                Assert.That(
                    pack.GameData.CapitalShips.Single(ship =>
                        ship.TypeID == shipID
                    ).MaxShieldStrength,
                    Is.EqualTo(shieldCapacity)
                );
            });
        }

        [Test]
        public void OpenExact_ThemeWithRetiredLegendSettings_PreservesFilterArtwork()
        {
            string contentRoot = Path.Combine(Path.GetTempPath(), "legacy-theme-" + Guid.NewGuid());
            try
            {
                ContentPack fixture = TestPackFixture.Install(contentRoot);
                string themePath = Path.Combine(
                    fixture.PackRootPath,
                    "Factions/Empire/Strategy/UI/theme.xml"
                );
                const string icon = "Pack/Assets/filter-icon";
                XDocument theme = XDocument.Load(themePath);
                theme
                    .Root.Element(nameof(FactionTheme))
                    .Add(
                        XElement.Parse(
                            "<GalacticInformationDisplay>"
                                + "<LegendSourcePosition><X>10</X><Y>20</Y></LegendSourcePosition>"
                                + "<CloseSourceInset><X>1</X><Y>2</Y></CloseSourceInset>"
                                + "<CloseUpImagePath>Pack/Assets/retired-close</CloseUpImagePath>"
                                + "<ClosePressedImagePath>Pack/Assets/retired-close</ClosePressedImagePath>"
                                + "<Categories><GalacticInformationCategoryTheme><Filters>"
                                + "<!-- Artwork configured by an older pack -->"
                                + "<GalacticInformationFilterTheme><Mode>PopularSupport</Mode>"
                                + $"<IconImagePath>{icon}</IconImagePath>"
                                + "<LegendImagePath>Pack/Assets/retired-legend</LegendImagePath>"
                                + "</GalacticInformationFilterTheme></Filters></GalacticInformationCategoryTheme>"
                                + "</Categories></GalacticInformationDisplay>"
                        )
                    );
                theme.Save(themePath);

                ContentPack pack = ContentPackLoader.OpenExact(
                    contentRoot,
                    fixture.Definition.ID,
                    fixture.Scenario.ID,
                    null
                );
                GalacticInformationDisplayTheme display = pack
                    .GameData.FactionThemes.Single(theme => theme.FactionInstanceID == "FNEMP1")
                    .GalacticInformationDisplay;
                Assert.That(
                    display.GetFilter(GalacticInformationFilterMode.PopularSupport).IconImagePath,
                    Is.EqualTo(icon)
                );
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [TestCase("Pack/Assets/faction-icon", "Pack/Assets/faction-icon")]
        [TestCase(null, "Pack/Assets/save-badge")]
        public void OpenExact_FactionIcon_UsesSharedLogoOrThemeBadge(string icon, string expected)
        {
            string contentRoot = Path.Combine(Path.GetTempPath(), "faction-icon-" + Guid.NewGuid());
            try
            {
                ContentPack fixture = TestPackFixture.Install(contentRoot);
                const string factionPath = "Factions/Empire/faction.xml";
                string manifestPath = Path.Combine(fixture.PackRootPath, factionPath);
                XDocument manifest = XDocument.Load(manifestPath);
                manifest.Root.SetElementValue(
                    nameof(ContentFactionDefinition.EditorIconImagePath),
                    icon
                );
                manifest.Save(manifestPath);

                string themePath = Path.Combine(
                    fixture.PackRootPath,
                    "Factions/Empire/Strategy/UI/theme.xml"
                );
                XDocument theme = XDocument.Load(themePath);
                theme
                    .Root.Element(nameof(FactionTheme))
                    .SetElementValue(
                        nameof(FactionTheme.SavedGameSlotIconImagePath),
                        "Pack/Assets/save-badge"
                    );
                theme.Save(themePath);

                ContentPack pack = ContentPackLoader.OpenExact(
                    contentRoot,
                    fixture.Definition.ID,
                    fixture.Scenario.ID,
                    null
                );
                Assert.That(pack.GetFactionIconImagePath("FNEMP1"), Is.EqualTo(expected));
            }
            finally
            {
                Directory.Delete(contentRoot, true);
            }
        }

        [Test]
        public void OpenExact_UniversalMenuMusic_AppliesWithoutAddingASaveRequirement()
        {
            WithClientOnlyMod(
                (pack, root) =>
                {
                    File.WriteAllText(
                        Path.Combine(Path.GetDirectoryName(root), "mod.xml"),
                        "<ContentModDefinition><ID>local</ID><DisplayName>Local UI</DisplayName>"
                            + "<Version>1.0.0</Version><ClientOnly>true</ClientOnly></ContentModDefinition>"
                    );
                    WriteFile(
                        root,
                        "Pack/pack.xml",
                        "<ContentPack Inherit='true'>"
                            + "<MainMenuMusicPath>Pack/new-music</MainMenuMusicPath></ContentPack>"
                    );
                    var applied = ContentPackLoader.OpenExact(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Scenario.ID,
                        null
                    );
                    Assert.That(applied.Definition.MainMenuMusicPath, Is.EqualTo("Pack/new-music"));
                    Assert.That(applied.CreateDefaultGameSummary().ModIDs, Is.Empty);
                }
            );
        }

        [Test]
        public void OpenExact_ClientOnlyTheme_AppliesLocalTheme()
        {
            WithClientOnlyMod(
                (pack, root) =>
                {
                    WriteFile(
                        root,
                        "Pack/Factions/Empire/Strategy/UI/theme.xml",
                        "<FactionThemes Inherit='true'><FactionTheme><FactionInstanceID>FNEMP1</FactionInstanceID><FactionPrimaryColorHex>ABCDEF</FactionPrimaryColorHex></FactionTheme></FactionThemes>"
                    );

                    ContentPack local = ContentPackLoader.OpenExact(
                        pack.ContentRootPath,
                        pack.Definition.ID,
                        pack.Scenario.ID,
                        null
                    );

                    Assert.That(
                        local
                            .GameData.FactionThemes.Single(theme =>
                                theme.FactionInstanceID == "FNEMP1"
                            )
                            .FactionPrimaryColorHex,
                        Is.EqualTo("ABCDEF")
                    );
                }
            );
        }

        /// <summary>
        /// Installs an isolated pack and an enabled local presentation mod for a loader assertion.
        /// </summary>
        /// <param name="assertion">The behavior to check against the pack and mod content root.</param>
        private static void WithClientOnlyMod(Action<ContentPack, string> assertion)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "client-mod-" + Guid.NewGuid().ToString("N")
            );
            try
            {
                ContentPack pack = TestPackFixture.Install(Path.Combine(directory, "Content"));
                string root = Path.Combine(directory, "Mods", "local");
                WriteFile(
                    root,
                    "mod.xml",
                    $"<ContentModDefinition><ID>local</ID><Version>1.0.0</Version><DisplayName>Local artwork</DisplayName><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion><ClientOnly>true</ClientOnly></ContentModDefinition>"
                );
                assertion(pack, Path.Combine(root, "Content"));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// Exercises discovery with an isolated installed pack and an unreadable authored draft.
        /// </summary>
        /// <param name="assertion">The discovery or resolution contract to check.</param>
        private static void WithMalformedDraft(Action<string> assertion)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "pack-draft-" + Guid.NewGuid().ToString("N")
            );
            string contentRoot = Path.Combine(directory, "Content");
            WritePackDefinition(contentRoot, "Base", "base", null);
            string draft = Path.Combine(directory, "Mods", "bad-draft");
            Directory.CreateDirectory(draft);
            File.WriteAllText(Path.Combine(draft, "pack.xml"), "<ContentPack>");
            try
            {
                assertion(contentRoot);
                Assert.AreEqual("<ContentPack>", File.ReadAllText(Path.Combine(draft, "pack.xml")));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// Creates a content root containing one base pack and one derived pack.
        /// </summary>
        /// <param name="basePackRoot">Receives the base pack root.</param>
        /// <param name="derivedPackRoot">Receives the derived pack root.</param>
        /// <returns>The temporary content root.</returns>
        private static string CreateDerivedPackFixture(
            out string basePackRoot,
            out string derivedPackRoot
        )
        {
            string contentRoot = Path.Combine(
                Path.GetTempPath(),
                "content-pack-inheritance-" + Guid.NewGuid().ToString("N")
            );
            basePackRoot = WritePackDefinition(contentRoot, "Base", "base-pack", null);
            derivedPackRoot = WritePackDefinition(
                contentRoot,
                "Derived",
                "derived-pack",
                "base-pack"
            );
            return contentRoot;
        }

        /// <summary>
        /// Runs a pack-resolution check with neither Packs nor Mods initially present.
        /// </summary>
        /// <param name="scenario">The operation using the isolated content root.</param>
        private static void WithEmptyInstallation(Action<string> scenario)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "pack-resolution-" + Guid.NewGuid().ToString("N")
            );
            string contentRoot = Path.Combine(directory, "Content");
            Directory.CreateDirectory(contentRoot);
            try
            {
                scenario(contentRoot);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// Writes one native pack release using the ordinary manifest format.
        /// </summary>
        /// <param name="contentRoot">The isolated content directory.</param>
        /// <param name="folder">The distinct release folder.</param>
        /// <param name="id">The pack identifier.</param>
        /// <param name="parent">The optional parent identifier.</param>
        /// <param name="version">The authored release.</param>
        private static void WritePackRelease(
            string contentRoot,
            string folder,
            string id,
            string parent,
            string version
        )
        {
            string root = WritePackDefinition(contentRoot, folder, id, parent);
            string path = Path.Combine(root, "pack.xml");
            var definition = ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(path);
            definition.Version = version;
            ContentDefinitionSerializer.Serialize(path, definition);
        }

        /// <summary>
        /// Writes a minimal content-pack definition beneath a temporary content root.
        /// </summary>
        /// <param name="contentRoot">The temporary content root.</param>
        /// <param name="directoryName">The pack directory name.</param>
        /// <param name="packID">The declared pack identifier.</param>
        /// <param name="basePackID">The optional inherited pack identifier.</param>
        /// <param name="version">The declared pack version.</param>
        /// <returns>The created pack root.</returns>
        private static string WritePackDefinition(
            string contentRoot,
            string directoryName,
            string packID,
            string basePackID,
            string version = "1.0.0"
        )
        {
            string packRoot = Path.Combine(contentRoot, "Packs", directoryName);
            Directory.CreateDirectory(packRoot);
            string baseElement = string.IsNullOrWhiteSpace(basePackID)
                ? string.Empty
                : $"<BasePackID>{basePackID}</BasePackID>";
            File.WriteAllText(
                Path.Combine(packRoot, "pack.xml"),
                $"<ContentPack><ID>{packID}</ID>{baseElement}<Version>{version}</Version></ContentPack>"
            );
            return packRoot;
        }

        /// <summary>
        /// Writes a file beneath a temporary pack root.
        /// </summary>
        /// <param name="packRoot">The pack root.</param>
        /// <param name="relativePath">The pack-relative file path.</param>
        /// <param name="contents">The file contents.</param>
        /// <returns>The absolute file path.</returns>
        private static string WriteFile(string packRoot, string relativePath, string contents)
        {
            string path = Path.Combine(
                packRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar)
            );
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, contents);
            return path;
        }
    }
}
