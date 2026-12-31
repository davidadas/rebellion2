using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using UnityEngine;

internal static class TestPackFixture
{
    internal static string SourceRoot =>
        Path.Combine(
            Application.dataPath,
            "Tests/EditMode/UnitTests/ContentEditor/Fixtures/EditorPack"
        );

    /// <summary>
    /// Loads a fresh generation configuration from the fixture pack.
    /// </summary>
    /// <returns>The test-owned generation configuration.</returns>
    internal static GameGenerationConfig CreateGenerationConfig()
    {
        return SerializationHelper.Deserialize<GameGenerationConfig>(
            File.ReadAllText(Path.Combine(SourceRoot, "Scenarios", "Standard", "generation.xml"))
        );
    }

    /// <summary>
    /// Installs the fixture pack and opens its configured scenario.
    /// </summary>
    /// <param name="contentRoot">The isolated content installation directory.</param>
    /// <returns>The loaded fixture pack.</returns>
    internal static ContentPack Install(string contentRoot)
    {
        const string packID = "editor-fixture";
        const string scenarioID = "standard";
        string fixtures = SourceRoot;
        string packRoot = Path.Combine(contentRoot, "Packs", packID);
        foreach (
            string source in Directory.EnumerateFiles(
                fixtures,
                "*.xml",
                SearchOption.AllDirectories
            )
        )
        {
            string target = Path.Combine(packRoot, Path.GetRelativePath(fixtures, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(source, target);
        }

        WriteApplicationFiles(contentRoot);
        ContentDefinitionSerializer.Serialize(
            Path.Combine(contentRoot, "catalog.xml"),
            new ContentCatalogDefinition { ActivePackID = packID, ActiveScenarioID = scenarioID }
        );
        return ContentPackLoader.OpenExact(contentRoot, packID, scenarioID, null);
    }

    /// <summary>
    /// Loads the persisted selection, failing if startup recovers with mods disabled.
    /// </summary>
    /// <param name="pack">The installed game pack.</param>
    /// <returns>The content opened at startup.</returns>
    internal static ContentPack RestartWithSelection(ContentPack pack)
    {
        var saved = UserSettingsManager.ReadContentSelection();
        return ContentPackLoader.OpenActive(
            pack.ContentRootPath,
            saved.ActivePackID,
            saved.ActiveScenarioID,
            saved.DisabledModIDs,
            saved.GetModLoadOrder,
            message => Assert.Fail(message),
            saved.GetModVersions,
            saved.GetPackVersion,
            saved.GetModProjectFolders
        );
    }

    /// <summary>
    /// Adds a selectable campaign to a working mod without changing the pack default.
    /// </summary>
    /// <param name="packRoot">The mod's pack overlay directory.</param>
    /// <param name="pack">The base game pack.</param>
    /// <param name="id">The additional campaign ID.</param>
    internal static void AddCampaign(string packRoot, ContentPack pack, string id)
    {
        string relative = $"Scenarios/{id}/scenario.xml";
        string target = Path.Combine(packRoot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        ContentDefinitionSerializer.Serialize(
            target,
            new ContentScenarioDefinition
            {
                ID = id,
                DisplayName = id,
                GenerationConfigPath = pack.Scenario.GenerationConfigPath,
                DefaultPlayerFactionID = pack.Scenario.DefaultPlayerFactionID,
                PlayableFactionIDs = new List<string>(pack.Scenario.PlayableFactionIDs),
            }
        );
        File.WriteAllText(
            Path.Combine(packRoot, "pack.xml"),
            $"<ContentPack Inherit='true'><ScenarioPaths><Path>{relative}</Path></ScenarioPaths></ContentPack>"
        );
    }

    /// <summary>
    /// Copies a managed assembly with a fixture-specific marker for code identity tests.
    /// </summary>
    /// <param name="path">The test DLL path.</param>
    /// <param name="marker">The bytes distinguishing this fixture version.</param>
    internal static void WriteAssembly(string path, string marker)
    {
        File.Copy(typeof(ContentPack).Assembly.Location, path, true);
        File.AppendAllText(path, marker);
    }

    /// <summary>
    /// Attaches a test-only gameplay assembly without executing it in the test process.
    /// </summary>
    /// <param name="pack">The installed fixture to layer the mod onto.</param>
    /// <returns>The fixture with a single enabled gameplay DLL.</returns>
    internal static ContentPack WithCodeMod(ContentPack pack)
    {
        var mod = ContentModDefinition.Create("raid", "1.0.0", "Raid", pack.Definition);
        string root = Path.Combine(
            ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
            mod.ID
        );
        Directory.CreateDirectory(Path.Combine(root, "Assemblies"));
        WriteAssembly(Path.Combine(root, "Assemblies", "raid.dll"), "unloaded");
        var resolver = new ContentFileResolver(
            pack.ContentRootPath,
            pack.PackRootPath,
            new[] { Path.Combine(root, "Content") },
            new[] { mod }
        );
        return new ContentPack(
            pack.ContentRootPath,
            pack.PackRootPath,
            resolver,
            pack.Definition,
            pack.Scenario,
            pack.Factions,
            pack.GameData,
            new Dictionary<string, ContentPreloadManifest>()
        );
    }

    /// <summary>
    /// Writes the application rules, preload lists, and schemas required by the fixture.
    /// </summary>
    /// <param name="contentRoot">The isolated content installation directory.</param>
    internal static void WriteApplicationFiles(string contentRoot)
    {
        string application = Path.Combine(contentRoot, "Application");
        string rules = Path.Combine(application, "Rules");
        Directory.CreateDirectory(rules);
        GameConfig config = TestConfig.Create();
        config.AI.Garrison.ResourceFacilitiesPerGarrison = 2;
        File.WriteAllText(Path.Combine(rules, "game.xml"), SerializationHelper.Serialize(config));

        string preloads = Path.Combine(application, "Preload");
        Directory.CreateDirectory(preloads);
        foreach (string id in new[] { "main-menu", "strategy" })
        {
            ContentDefinitionSerializer.Serialize(
                Path.Combine(preloads, id + ".xml"),
                new ContentPreloadManifest { TexturesPerFrame = 1 }
            );
        }

        // Runtime fixtures use the typed loader. Schema validation has its own cases.
        string schemas = Path.Combine(application, "Schemas");
        Directory.CreateDirectory(schemas);
        XNamespace xs = "http://www.w3.org/2001/XMLSchema";
        foreach (
            (string file, string element) in new Dictionary<string, string>
            {
                ["game-config.xsd"] = "GameConfig",
                ["generation-config.xsd"] = "GameGenerationConfig",
                ["game-events.xsd"] = "GameEvents",
                ["message-definitions.xsd"] = "MessageDefinitions",
            }
        )
        {
            new XElement(
                xs + "schema",
                new XAttribute(XNamespace.Xmlns + "xs", xs.NamespaceName),
                new XElement(
                    xs + "element",
                    new XAttribute("name", element),
                    new XAttribute("type", "xs:anyType")
                )
            ).Save(Path.Combine(schemas, file));
        }
    }
}
