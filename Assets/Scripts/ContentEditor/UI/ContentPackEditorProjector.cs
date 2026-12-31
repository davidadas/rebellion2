using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Units;

/// <summary>
/// Projects authored records into form choices and workspace navigation targets.
/// </summary>
internal static class ContentPackEditorProjector
{
    /// <summary>
    /// Derives the visible inspector page and tab from one requested selection.
    /// </summary>
    /// <param name="record">The requested definition.</param>
    /// <param name="page">Its logical navigation page.</param>
    /// <param name="sector">The map context to display.</param>
    /// <param name="section">The previously selected inspector tab.</param>
    /// <param name="previousPage">The page that owned the previous tab selection.</param>
    /// <returns>The complete read-only selection presentation.</returns>
    internal static ContentPackEditorSelection BuildSelection(
        ContentPackEditorRecord record,
        ContentEditorTreeNode page,
        ContentPackEditorRecord sector,
        string section,
        ContentEditorTreeNode previousPage = null
    )
    {
        ContentEditorTreeNode visiblePage =
            page != null && (page.Fields != null || page.Key != record?.Key) ? page : null;
        if (page?.IsAudio == true)
        {
            HashSet<string> sections = page
                .Fields.Select(ContentEditorAudioCatalog.Section)
                .ToHashSet();
            if (!sections.Contains(section))
                section = ContentPackEditorView.AudioSections.First(sections.Contains);
        }
        else if (record?.Kind == "GameEvent")
            section = "General";
        else if (page?.MissionID != null)
        {
            bool hasRules = page.HasMissionRules;
            bool keepSection =
                previousPage?.MissionID != null
                && (
                    section switch
                    {
                        "Rules" => hasRules,
                        "General" => page.MissionPresentations.Count > 0,
                        "Advanced" => true,
                        _ => false,
                    }
                );
            if (!keepSection)
                section = hasRules ? "Rules" : "General";
        }
        else if (
            section is "Advanced" or "Rules"
            || ContentPackEditorView.AudioSections.Contains(section)
            || page?.Fields != null
            || section == "Encyclopedia" && !ContentEditorContentSections.HasEncyclopedia(record)
        )
            section = "General";
        if (page?.Key == ContentEditorContentSections.NeutralThemePageKey)
            section = page.Fields.Any(field =>
                ContentEditorContentSections.IsFactionInterfaceField(field, neutral: true)
            )
                ? "Interfaces"
                : "Colors";
        else if (
            page?.Key.StartsWith("factions/", StringComparison.Ordinal) == true
            && record?.Kind == nameof(FactionTheme)
        )
            section = page.Fields.Any(field => field.Group == nameof(FactionTheme.ColorScheme))
                ? "Colors"
                : "Default backgrounds";
        if (record?.Catalog.IsMap == true)
            section = "General";
        return new ContentPackEditorSelection(record, visiblePage, sector, section);
    }

    /// <summary>
    /// Resolves one field's display choices without giving its control a mutable project.
    /// </summary>
    /// <param name="project">The source authoring project.</param>
    /// <param name="field">The field being presented.</param>
    /// <returns>The field presentation and its read-only directory query.</returns>
    /// <param name="referenceLabels">An optional set of choices supplied by the editing context.</param>
    /// <param name="assets">The optional store owning thumbnails for shared image choices.</param>
    internal static ContentPackEditorFieldRenderData BuildField(
        ContentPackEditorProject project,
        ContentPackEditorField field,
        IReadOnlyDictionary<string, string> referenceLabels = null,
        ContentAssets assets = null
    )
    {
        IReadOnlyDictionary<string, string> images = ContentEditorPlanetArtwork.IsImageField(field)
            ? ContentEditorPlanetArtwork.GetChoices(project, field)
            : null;
        referenceLabels ??= project.GetReferenceOptions(field);
        if (
            referenceLabels == null
            && field.Record.Kind == "Starfighter"
            && field.MemberName == "Role"
        )
        {
            referenceLabels = field.Choices.ToDictionary(
                role => role,
                ContentPackEditorField.FormatName
            );
        }
        if (
            referenceLabels == null
            && field.Record.Kind == "Trait"
            && field.XmlElement.Name.LocalName == "Modifier"
            && field.MemberName == "Stat"
        )
            referenceLabels = field
                .Choices.Where(choice => choice != nameof(OfficerTraitStat.None))
                .ToDictionary(
                    choice => choice,
                    choice =>
                        choice switch
                        {
                            "ShipResearch" => "Ship research success",
                            "FacilityResearch" => "Facility research success",
                            "TroopResearch" => "Troop research success",
                            _ => ContentPackEditorField.FormatName(choice),
                        }
                );
        if (
            referenceLabels == null
            && field.Record.Kind == "Trait"
            && field.XmlElement.Name.LocalName == "Modifier"
            && field.MemberName == "Scope"
        )
            referenceLabels = new Dictionary<string, string>
            {
                [nameof(OfficerTraitModifierScope.Self)] = "This officer",
                [nameof(OfficerTraitModifierScope.Group)] = "Officer group",
            };
        return new ContentPackEditorFieldRenderData(
            field,
            referenceLabels,
            () => project.GetMediaFiles(field),
            images,
            ContentEditorPlanetArtwork.IsImageField(field)
                && ContentEditorPlanetArtwork.GetReplacementPath(project, field) != null,
            images == null || assets == null
                ? null
                : images.Keys.ToDictionary(
                    address => address,
                    address => GetMediaImage(assets, address)
                )
        );
    }

    /// <summary>
    /// Loads an optional thumbnail while keeping an invalid existing address repairable.
    /// </summary>
    /// <param name="assets">The owner of loaded sprites and textures.</param>
    /// <param name="address">The selected or available artwork address.</param>
    /// <returns>The shared sprite, or null for an empty, missing, or invalid address.</returns>
    private static UnityEngine.Sprite GetMediaImage(ContentAssets assets, string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;
        try
        {
            return assets.GetSprite(address);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Finds the sector containing a planet without modifying the source catalog.
    /// </summary>
    /// <param name="record">The selected authored record.</param>
    /// <returns>The containing sector, or null for a non-planet record.</returns>
    internal static ContentPackEditorRecord GetParentSector(ContentPackEditorRecord record) =>
        record?.Kind == "Planet"
            ? record.Catalog.Records.FirstOrDefault(sector =>
                sector.Planets.Any(planet => planet.Element == record.Element)
            )
            : null;
}
