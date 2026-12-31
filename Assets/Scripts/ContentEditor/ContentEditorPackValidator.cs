using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Checks that a loaded authored scenario can construct and initialize a playable campaign.
/// </summary>
internal static class ContentEditorPackValidator
{
    private const int _mediaFrameBudgetMilliseconds = 8;

    /// <summary>
    /// Checks authored references, campaign startup, and media decoding while keeping authoring responsive.
    /// </summary>
    /// <param name="project">The saved working content to validate.</param>
    /// <param name="progress">Optional status reporting for the current validation check.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="mediaResolver">The working media layer for a document-only snapshot.</param>
    /// <param name="checkStartupAndMedia">Whether to exercise campaign startup and decode media.</param>
    /// <returns>Non-blocking authoring warnings after all requested checks succeed.</returns>
    public static async Task<IReadOnlyList<string>> ValidateAsync(
        ContentPackEditorProject project,
        Action<string> progress = null,
        CancellationToken cancellationToken = default,
        ContentFileResolver mediaResolver = null,
        bool checkStartupAndMedia = true
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Yield();
        List<string> warnings = new List<string>();
        var shipModels = new ShipModelChecks();
        ValidateFields(project, mediaResolver, shipModels);
        foreach (ContentPack pack in LoadScenarios(project))
        {
            cancellationToken.ThrowIfCancellationRequested();
            CampaignContentValidator.ValidateDefinitions(pack);
            if (!checkStartupAndMedia)
            {
                await Task.Yield();
                continue;
            }
            ValidateStrategyMusic(project, pack);
            warnings.AddRange(GetWarnings(pack));
            foreach (GameSummary summary in CampaignContentValidator.GetStartupConfigurations(pack))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(
                    $"Checking scenario: {pack.Scenario.ID} ({summary.PlayerFactionID}, {summary.GalaxySize}, {summary.Difficulty}, {summary.ResourceAvailability})"
                );
                ValidateStartup(pack, summary);
                await Task.Yield();
            }
        }
        if (checkStartupAndMedia)
            await ValidateMediaAsync(
                project,
                progress,
                cancellationToken,
                mediaResolver,
                shipModels,
                warnings
            );
        cancellationToken.ThrowIfCancellationRequested();
        return warnings.Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Validates the effective soundtrack of each playable faction before media export.
    /// </summary>
    /// <param name="project">The project supplying the editable theme documents.</param>
    /// <param name="pack">The scenario and its resolved faction themes.</param>
    private static void ValidateStrategyMusic(ContentPackEditorProject project, ContentPack pack)
    {
        foreach (FactionTheme theme in pack.GameData.FactionThemes)
        {
            string id = theme.FactionInstanceID;
            if (
                !pack.Scenario.PlayableFactionIDs.Contains(id)
                || StrategyMusicTheme.GetPlaybackError(theme.StrategyMusic) is not string error
            )
                continue;
            ContentPackEditorRecord owner = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .FirstOrDefault(record =>
                    record.Kind == nameof(FactionTheme)
                    && (string)record.Element.Element(nameof(FactionTheme.FactionInstanceID)) == id
                );
            string address = owner?.Catalog.Document.Address;
            InvalidDataException exception = new($"{address} · {id} · {error}");
            throw new ContentEditorValidationIssue(exception, address).AttachToException();
        }
    }

    /// <summary>
    /// Checks one game launch and links a failed startup to its scenario rules.
    /// </summary>
    /// <param name="pack">The composed pack and selected scenario.</param>
    /// <param name="summary">The launch settings being checked.</param>
    internal static void ValidateStartup(ContentPack pack, GameSummary summary)
    {
        try
        {
            CampaignContentValidator.ValidateStartup(pack, summary);
        }
        catch (InvalidDataException exception)
        {
            new ContentEditorValidationIssue(
                exception,
                "Pack/" + pack.Scenario.GenerationConfigPath.Replace('\\', '/'),
                "Galaxy"
            ).AttachToException();
            throw;
        }
    }

    /// <summary>
    /// Reports legal definitions that disable production, missions, or bookmark rows.
    /// </summary>
    /// <param name="pack">The validated scenario and effective inherited catalogs.</param>
    /// <returns>Warnings identifying the affected scenario and definition.</returns>
    private static IEnumerable<string> GetWarnings(ContentPack pack)
    {
        GameDataCatalog data = pack.GameData;
        string prefix = $"Scenario '{pack.Scenario.ID}': ";
        foreach (Building building in data.Buildings)
            if (building.ProductionType != ManufacturingType.None && building.ProcessRate == 0)
                yield return prefix
                    + $"Building '{building.TypeID}' has a zero production rate and cannot produce units.";
        IEnumerable<IManufacturable> products = data
            .Buildings.Where(building => building.BuildingType != BuildingType.Headquarters)
            .Cast<IManufacturable>()
            .Concat(data.CapitalShips)
            .Concat(data.Starfighters)
            .Concat(data.Regiments)
            .Concat(data.SpecialForces);
        foreach (IManufacturable product in products)
            if (product.ManufacturingFactionInstanceIDs is { Count: 0 })
                yield return prefix
                    + $"Product '{product.GetTypeID()}' has no allowed manufacturing factions and cannot be built.";
        foreach (var faction in data.Factions)
            if (
                ContentPackEditorFieldSchema.MissionIDs.All(id =>
                    faction.DisallowedMissionTypeIDs?.Contains(id) == true
                )
            )
                yield return prefix
                    + $"Faction '{faction.InstanceID}' disables every normal mission type.";
        foreach (FactionTheme theme in new FactionThemeLibrary(data.FactionThemes).GetAllThemes())
            if (theme.StrategyBookmarkLayout?.GetSlotCount() == 0)
                yield return prefix
                    + $"Faction theme '{theme.FactionInstanceID}' has no usable bookmark rows.";
    }

    /// <summary>
    /// Decodes referenced media once per resolved file while releasing each asset before continuing.
    /// </summary>
    /// <param name="project">The saved working content to validate.</param>
    /// <param name="progress">Optional status reporting for the current asset.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="mediaResolver">The working media layer for a document-only snapshot.</param>
    /// <param name="shipModels">The scenes selected by each authored ship.</param>
    /// <param name="warnings">Notices for checks that could only verify file availability.</param>
    /// <returns>The completion of referenced-media validation.</returns>
    private static async Task ValidateMediaAsync(
        ContentPackEditorProject project,
        Action<string> progress,
        CancellationToken cancellationToken,
        ContentFileResolver mediaResolver,
        ShipModelChecks shipModels,
        List<string> warnings
    )
    {
        ContentFileResolver resolver = mediaResolver ?? project.CreateResolver();
        HashSet<string> checkedFiles = new HashSet<string>(StringComparer.Ordinal);
        Stopwatch batch = Stopwatch.StartNew();
        foreach (
            (ContentPackEditorField field, string candidate) in project.GetMediaReferences(resolver)
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                string file =
                    resolver.ResolveFile(candidate, field.MediaExtensions)
                    ?? throw new FileNotFoundException("Media not found: " + candidate);
                if (!checkedFiles.Add(file))
                    continue;
                if (
                    field.MediaType == ContentPackEditorMediaType.Video
                    && LaunchArguments.DisableVideos
                )
                    warnings.Add(
                        "Video playback is disabled. Video files were checked for availability only."
                    );
                progress?.Invoke("Checking media: " + candidate);
                await ContentEditorMediaValidator.ValidateAsync(
                    resolver,
                    candidate,
                    field.MediaType,
                    cancellationToken,
                    models =>
                        shipModels.ValidateGeometryAsync(models, file, candidate, cancellationToken)
                );
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or InvalidDataException
                            or UnauthorizedAccessException
                )
            {
                if (ContentEditorValidationIssue.FromException(exception) == null)
                    new ContentEditorValidationIssue(
                        exception,
                        field,
                        exception.Message,
                        candidate
                    ).AttachToException();
                throw;
            }
            if (batch.ElapsedMilliseconds >= _mediaFrameBudgetMilliseconds)
            {
                await Task.Yield();
                batch.Restart();
            }
        }
    }

    /// <summary>
    /// Loads each scenario declared by the working project.
    /// </summary>
    /// <param name="project">The working content to check.</param>
    /// <returns>The loaded catalogs in scenario order.</returns>
    private static IEnumerable<ContentPack> LoadScenarios(ContentPackEditorProject project)
    {
        ContentFileResolver resolver = project.CreateResolver();
        string[] scenarios = project
            .Definition.ScenarioPaths.Select(path =>
                ContentDefinitionSerializer
                    .DeserializeText<ContentScenarioDefinition>(
                        ContentXmlOverrides.Load(resolver, "Pack/" + path)
                    )
                    .ID
            )
            .Append(project.Definition.DefaultScenarioID)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (string scenario in scenarios)
            yield return ContentPackLoader.OpenFolder(
                project.ContentRootPath,
                project.ProjectRootPath,
                scenario,
                project.Definition.ID,
                project.Definition.Version,
                project.Dependencies
            );
    }

    /// <summary>
    /// Checks authored fields before startup, including values narrowed by deserialization.
    /// </summary>
    /// <param name="project">The saved project or immutable play/export snapshot.</param>
    /// <param name="mediaResolver">The working media layer for a document-only snapshot.</param>
    internal static void ValidateFields(
        ContentPackEditorProject project,
        ContentFileResolver mediaResolver = null
    ) => ValidateFields(project, mediaResolver, new ShipModelChecks());

    /// <summary>
    /// Stops at the first invalid field before decoding any model scenes.
    /// </summary>
    /// <param name="project">The working pack or saved snapshot.</param>
    /// <param name="mediaResolver">The media layers for the working pack.</param>
    /// <param name="shipModels">The scene selections collected for media validation.</param>
    private static void ValidateFields(
        ContentPackEditorProject project,
        ContentFileResolver mediaResolver,
        ShipModelChecks shipModels
    )
    {
        if (project.IsDirty)
            throw new InvalidOperationException("Save the project before validating it.");
        ContentEditorValidationIssue issue = GetFieldErrors(project, mediaResolver, shipModels)
            .FirstOrDefault();
        if (issue != null)
            throw issue.AttachToException();
    }

    /// <summary>
    /// Checks current document fields and their media references without saving the pack.
    /// </summary>
    /// <param name="project">The working pack or a saved snapshot.</param>
    /// <param name="mediaResolver">The working media layer for a document-only snapshot.</param>
    /// <returns>All field failures from the completed structural pass.</returns>
    internal static IReadOnlyList<ContentEditorValidationIssue> GetFieldErrors(
        ContentPackEditorProject project,
        ContentFileResolver mediaResolver = null
    ) => GetFieldErrors(project, mediaResolver, new ShipModelChecks());

    /// <summary>
    /// Checks the working catalogs and collects the model scenes required by a full validation.
    /// </summary>
    /// <param name="project">The working pack or saved snapshot.</param>
    /// <param name="mediaResolver">The media layers for the working pack.</param>
    /// <param name="shipModels">The scene selections collected for media validation.</param>
    /// <returns>The failures with their authored record and field.</returns>
    private static IReadOnlyList<ContentEditorValidationIssue> GetFieldErrors(
        ContentPackEditorProject project,
        ContentFileResolver mediaResolver,
        ShipModelChecks shipModels
    )
    {
        IReadOnlyList<ContentPackEditorCatalog> catalogs = project.GetCatalogs();
        foreach (ContentPackEditorCatalog catalog in catalogs)
            catalog.ValidateAuthoredTypeIDs();
        ContentFileResolver resolver = mediaResolver ?? project.CreateResolver();
        IReadOnlyDictionary<string, string> factions = project.GetFactionOptions();
        IReadOnlyDictionary<string, string> traits = project.GetTraitOptions();
        List<ContentEditorValidationIssue> issues = new List<ContentEditorValidationIssue>();
        foreach (
            ContentPackEditorRecord record in catalogs
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => new[] { record }.Concat(record.Planets))
        )
        {
            if (record.Kind is nameof(CapitalShip) or nameof(Starfighter))
                shipModels.CheckRecord(record, resolver, issues);
            foreach (ContentPackEditorField field in GetValidatedFields(record))
            {
                try
                {
                    project.ValidateFieldValues(field, field.Values, resolver, factions, traits);
                    if (
                        field.IsExitAnimation
                        && !string.IsNullOrWhiteSpace(field.Value)
                        && !string.IsNullOrWhiteSpace(
                            field.Container.Element(nameof(MainMenuControlLayout.ImagePath))?.Value
                        )
                    )
                        throw new ArgumentException(
                            "Choose either a static image or an animation sheet for the exit control."
                        );
                }
                catch (ArgumentException exception)
                {
                    string detail = exception.Message.Split('\n')[0];
                    ArgumentException contextual = new ArgumentException(
                        detail.StartsWith(field.Document.Address + ":", StringComparison.Ordinal)
                            ? detail
                            : $"{field.Document.Address}: {record.ID} / {field.Caption}: {detail}",
                        exception
                    );
                    issues.Add(new ContentEditorValidationIssue(contextual, field, detail));
                }
            }
        }
        issues.AddRange(GetStartingPlanetErrors(catalogs, factions));
        return issues;
    }

    /// <summary>
    /// Finds deprecated read aliases in authored XML before the form can project them into current fields.
    /// </summary>
    /// <param name="project">The working project.</param>
    /// <param name="document">The edited source, or null to check all authored documents.</param>
    /// <returns>Warnings linking to the exact deprecated elements or attributes.</returns>
    internal static IReadOnlyList<ContentEditorValidationIssue> GetDeprecatedFieldWarnings(
        ContentPackEditorProject project,
        ContentPackEditorDocument document = null
    )
    {
        var aliases = new Dictionary<Type, HashSet<string>>();
        var warnings = new List<ContentEditorValidationIssue>();
        foreach (
            ContentPackEditorDocument source in document == null
                ? project.Documents
                : new[] { document }
        )
        {
            if (string.IsNullOrEmpty(source.AuthoredText))
                continue;
            XElement root;
            try
            {
                root = XElement.Parse(
                    XElement.Parse(source.AuthoredText).ToString(),
                    LoadOptions.SetLineInfo
                );
            }
            catch (XmlException)
            {
                continue;
            }
            foreach (XElement owner in root.DescendantsAndSelf())
            {
                if (
                    SerializationMetadata.GetDeprecatedAliasReplacement(owner.Name.LocalName)
                    != null
                )
                    warnings.Add(CreateDeprecatedFieldWarning(source, owner.Name.LocalName, owner));
                if (!owner.HasElements && !owner.HasAttributes)
                    continue;
                Type type =
                    ContentPackEditorFieldSchema.GetRecordType(owner)
                    ?? ContentPackEditorFieldSchema.GetValueType(root, owner);
                if (type == null)
                    continue;
                if (!aliases.TryGetValue(type, out HashSet<string> names))
                {
                    names = type.GetMembers(
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                        )
                        .SelectMany(member =>
                            member.GetCustomAttributes<PersistableReadAliasAttribute>()
                        )
                        .Where(alias => alias.Deprecated)
                        .Select(alias => alias.Name)
                        .ToHashSet(StringComparer.Ordinal);
                    aliases.Add(type, names);
                }
                foreach (
                    XElement element in owner
                        .Elements()
                        .Where(item => names.Contains(item.Name.LocalName))
                )
                    warnings.Add(
                        CreateDeprecatedFieldWarning(source, element.Name.LocalName, element)
                    );
                foreach (
                    XAttribute attribute in owner
                        .Attributes()
                        .Where(item => names.Contains(item.Name.LocalName))
                )
                    warnings.Add(
                        CreateDeprecatedFieldWarning(source, attribute.Name.LocalName, attribute)
                    );
            }
        }
        return warnings;
    }

    /// <summary>
    /// Links a deprecated name to its authored XML position.
    /// </summary>
    /// <param name="source">The document containing the deprecated member.</param>
    /// <param name="name">The deprecated XML name.</param>
    /// <param name="location">The authored XML node with its line information.</param>
    /// <returns>The navigable authoring warning.</returns>
    private static ContentEditorValidationIssue CreateDeprecatedFieldWarning(
        ContentPackEditorDocument source,
        string name,
        IXmlLineInfo location
    ) =>
        new(
            new InvalidDataException(
                $"{source.DisplayName} · Line {location.LineNumber} · {name} is deprecated."
            ),
            source.Address,
            xmlLocation: (location.LineNumber, location.LinePosition)
        );

    /// <summary>
    /// Includes required ship classifications even when the document omits them.
    /// </summary>
    /// <param name="record">The authored definition to validate.</param>
    /// <returns>The fields to validate, including an absent classification for a ship.</returns>
    private static IEnumerable<ContentPackEditorField> GetValidatedFields(
        ContentPackEditorRecord record
    )
    {
        IReadOnlyList<ContentPackEditorField> fields = record.GetFields();
        if (record.Kind == nameof(FactionTheme))
            return fields.Where(field => !field.IsInactiveAdvisorAssignment);
        if (fields.Any(field => field.IsRequiredShipRole))
            return fields;
        return record.Kind switch
        {
            nameof(Starfighter) => fields.Append(record.GetField(nameof(Starfighter.Role))),
            nameof(CapitalShip) => fields.Append(record.GetField(nameof(CapitalShip.Roles))),
            _ => fields,
        };
    }

    /// <summary>
    /// Checks fixed starting planets against the effective galaxy, including absent selections.
    /// </summary>
    /// <param name="catalogs">The authored galaxy and starting setups.</param>
    /// <param name="factions">The display names of the configured factions.</param>
    /// <returns>Issues targeting the affected starting-planet fields.</returns>
    private static IEnumerable<ContentEditorValidationIssue> GetStartingPlanetErrors(
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyDictionary<string, string> factions
    )
    {
        HashSet<string> planetIDs = catalogs
            .Where(catalog => catalog.IsMap)
            .SelectMany(catalog => catalog.Records)
            .SelectMany(sector => sector.Planets)
            .Select(planet =>
                (string)planet.Element.Element("TypeID")
                ?? (string)planet.Element.Attribute("TypeID")
            )
            .ToHashSet(StringComparer.Ordinal);
        foreach (
            ContentPackEditorRecord setup in catalogs
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == nameof(GameGenerationConfig))
        )
        foreach (XElement planet in setup.Element.Descendants(nameof(StartingPlanet)))
        {
            if (
                bool.TryParse(
                    planet.Element(nameof(StartingPlanet.PickFromRim))?.Value,
                    out bool fromRim
                ) && fromRim
            )
                continue;

            string value = planet.Element(nameof(StartingPlanet.PlanetTypeID))?.Value;
            if (!string.IsNullOrWhiteSpace(value) && planetIDs.Contains(value))
                continue;

            ContentPackEditorField field = setup
                .GetFields(planet)
                .Single(item => item.MemberName == nameof(StartingPlanet.PlanetTypeID));
            string factionID = planet
                .Parent?.Parent?.Element(nameof(FactionSetup.FactionID))
                ?.Value;
            string faction =
                factionID == null
                    ? "Faction setup"
                    : factions.GetValueOrDefault(factionID, factionID);
            int entry = planet.ElementsBeforeSelf(planet.Name).Count() + 1;
            string detail = string.IsNullOrWhiteSpace(value)
                ? "Choose a starting planet."
                : $"Planet '{value}' is missing from the galaxy. Choose a starting planet.";
            yield return new ContentEditorValidationIssue(
                new InvalidDataException($"{faction}, starting planet {entry}. {detail}"),
                field,
                detail
            );
        }
    }

    /// <summary>
    /// Selects levels per ship and retains one geometry check per resolved file and scene.
    /// </summary>
    private sealed class ShipModelChecks
    {
        private readonly Dictionary<
            string,
            (IReadOnlyList<string> Names, int? DefaultIndex)?
        > metadata = new();
        private readonly Dictionary<
            string,
            Dictionary<int, (ContentPackEditorField Field, int Level)>
        > selections = new();

        /// <summary>
        /// Resolves the record's ordered LODs against the same scene directory used by combat.
        /// </summary>
        /// <param name="record">The capital ship or fighter being edited.</param>
        /// <param name="resolver">The current project's media layers.</param>
        /// <param name="issues">The navigable errors found during this validation.</param>
        internal void CheckRecord(
            ContentPackEditorRecord record,
            ContentFileResolver resolver,
            List<ContentEditorValidationIssue> issues
        )
        {
            XElement element = record.Element.Element(nameof(CapitalShip.Model));
            if (element == null)
                return;
            ContentPackEditorField field = record.GetShipModelPath();
            try
            {
                var model = (ShipModel)
                    ContentPackEditorRecord.ReadPreviewValue(
                        element,
                        typeof(ShipModel),
                        out string error
                    );
                if (model == null)
                    throw new InvalidDataException(error);
                string file = null;
                (IReadOnlyList<string> Names, int? DefaultIndex)? scenes = null;
                if (!string.IsNullOrWhiteSpace(model.ModelPath))
                {
                    string address = field.GetMediaAddress(model.ModelPath);
                    file = resolver.ResolveFile(address, field.MediaExtensions);
                    if (file == null)
                        return; // The media field reports the missing file.
                    if (!metadata.TryGetValue(file, out scenes))
                    {
                        using ContentAssets assets = new(resolver);
                        using ContentModelCache models = new(assets);
                        metadata[file] = scenes = models.ReadSceneMetadata(address);
                    }
                    if (scenes == null)
                        throw new InvalidDataException($"Cannot read model scenes from {address}.");
                }
                var details = ShipModelArtwork.SelectDetails(
                    model,
                    record.Kind == nameof(Starfighter),
                    scenes?.Names,
                    scenes?.DefaultIndex
                );
                for (int level = 0; level < details.Length; level++)
                {
                    if (details[level].SceneIndex is not int index)
                        continue;
                    if (!selections.TryGetValue(file, out var selected))
                        selections[file] = selected = new();
                    selected.TryAdd(index, (field, level));
                }
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or InvalidDataException
                            or UnauthorizedAccessException
                            or InvalidOperationException
                            or ArgumentException
                )
            {
                string detail = exception.Message;
                issues.Add(
                    new ContentEditorValidationIssue(
                        new InvalidDataException(
                            $"{field.Document.Address}: {record.ID}: {detail}",
                            exception
                        ),
                        field,
                        detail
                    )
                );
            }
        }

        /// <summary>
        /// Imports each selected scene once while its GLB is open for media validation.
        /// </summary>
        /// <param name="models">The temporary cache for this model.</param>
        /// <param name="file">The resolved file shared by all referencing ships.</param>
        /// <param name="address">The scoped address used for this import.</param>
        /// <param name="cancellationToken">Cancels the import.</param>
        /// <returns>The completion of the selected scene checks.</returns>
        internal async Task ValidateGeometryAsync(
            ContentModelCache models,
            string file,
            string address,
            CancellationToken cancellationToken
        )
        {
            if (!selections.TryGetValue(file, out var selected))
                return;
            foreach (var selection in selected)
            {
                var (field, level) = selection.Value;
                try
                {
                    if (!await models.PreloadSceneAsync(address, selection.Key, cancellationToken))
                        throw new InvalidDataException("The selected scene has no mesh geometry.");
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    string detail = $"{field.Record.ID}, LOD {level}: {exception.Message}";
                    throw new ContentEditorValidationIssue(
                        new InvalidDataException(detail, exception),
                        field,
                        detail
                    ).AttachToException();
                }
            }
        }
    }
}
