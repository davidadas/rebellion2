using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Content;

/// <summary>
/// Organizes recordings by where they play. Each field keeps its actual theme as its owner.
/// </summary>
internal static class ContentEditorAudioPages
{
    /// <summary>
    /// Creates one page per screen, sharing the same theme records as the interface inspector.
    /// </summary>
    /// <param name="pack">The manifest supplying the main menu recording.</param>
    /// <param name="themes">The available faction and default themes.</param>
    /// <param name="catalogs">Gameplay records with existing media assignments.</param>
    /// <param name="factions">Faction names for message recordings.</param>
    /// <param name="presentationOnly">Whether the project edits presentation files only.</param>
    /// <returns>The Audio branch with its nonempty screen pages.</returns>
    internal static ContentEditorTreeNode Create(
        ContentPackEditorRecord pack,
        IReadOnlyList<ContentPackEditorRecord> themes,
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyDictionary<string, string> factions,
        bool presentationOnly
    )
    {
        ContentEditorTreeNode root = new("audio", "Audio", 0);
        ContentEditorAudioFiles files = new(pack, themes, catalogs, factions, presentationOnly);
        IReadOnlyList<ContentPackEditorField> fields = files.ThemeFields;
        Add(
            root,
            "main-menu",
            "Main menu",
            pack.GetFields()
                .Where(field => field.MemberName == nameof(ContentPackDefinition.MainMenuMusicPath))
                .Concat(files.For("main-menu"))
        );
        Add(root, "loading", "Loading screen", files.For("loading"));
        Add(
            root,
            "strategy",
            "Strategy screen",
            fields.Where(field => !field.IsTacticalCue).Concat(files.For("strategy"))
        );
        Add(
            root,
            "tactical",
            "Tactical screen",
            presentationOnly
                ? fields.Where(field => field.IsTacticalCue)
                : fields.Where(field => field.IsTacticalCue).Concat(MissingCues(themes, fields))
        );
        Add(root, "officers", "Officer voices", files.For("officers"));
        Add(root, "weapons", "Weapons", files.For("weapons"));
        Add(root, "messages", "Messages", files.For("messages"));
        Add(root, "events", "Events", files.For("events"));
        return root;
    }

    /// <summary>
    /// Registers the page and its editable theme owners in the same order as the project.
    /// </summary>
    /// <param name="root">The Audio navigation branch.</param>
    /// <param name="key">The stable suffix used during project reloads.</param>
    /// <param name="caption">The workspace name.</param>
    /// <param name="source">The recordings used on this screen.</param>
    private static void Add(
        ContentEditorTreeNode root,
        string key,
        string caption,
        IEnumerable<ContentPackEditorField> source
    )
    {
        ContentPackEditorField[] fields = source.ToArray();
        if (fields.Length == 0)
            return;
        ContentPackEditorRecord first = fields[0].Record;
        ContentPackEditorRecord[] owners = fields
            .Select(field => field.Record)
            .Where(record => record.Kind == nameof(FactionTheme) || key == "strategy")
            .Distinct()
            .OrderByDescending(IsDefault)
            .ToArray();
        root.Children.Add(
            new ContentEditorTreeNode(
                "audio/" + key,
                caption,
                1,
                first,
                first.Catalog,
                fields,
                owners
            )
        );
    }

    /// <summary>
    /// Mirrors tactical playback. A faction can override each shared sound, while voice
    /// assignments belong to individual factions even when they use the same cue name.
    /// </summary>
    /// <param name="themes">The project themes, including any newly created faction.</param>
    /// <param name="fields">The recordings declared in the project.</param>
    /// <returns>Editable placeholders which leave the XML alone until the first change.</returns>
    private static IEnumerable<ContentPackEditorField> MissingCues(
        IReadOnlyList<ContentPackEditorRecord> themes,
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        const string sounds = nameof(SpaceCombatTheme.SoundEffects);
        const string voices = nameof(SpaceCombatTheme.VoiceSet);
        if (
            !fields.Any(field => field.IsTacticalCue)
            && !themes.Any(theme => theme.Element.Element(nameof(FactionTheme.SpaceCombat)) != null)
        )
            yield break;

        Dictionary<string, XElement> shared = new(StringComparer.Ordinal);
        HashSet<string> voiceNames = new(StringComparer.Ordinal);
        foreach (ContentPackEditorField field in fields.Where(field => field.IsTacticalCue))
        {
            string name = ContentEditorAudioFiles.CueName(field.Container);
            if (string.IsNullOrEmpty(name))
                continue;
            if (field.Container.Parent?.Name == voices)
                voiceNames.Add(name);
            else if (IsDefault(field.Record))
                shared.TryAdd(name, field.XmlElement);
        }

        // Selection requests this exact cue even in packs with faction names in older entries.
        shared.TryAdd(nameof(TacticalCombatSound.FighterSelection), null);
        foreach (ContentPackEditorRecord theme in themes)
        {
            XElement combat =
                theme.Element.Element(nameof(FactionTheme.SpaceCombat))
                ?? new XElement(nameof(FactionTheme.SpaceCombat));
            HashSet<string> effects = Names(combat, sounds);
            foreach (KeyValuePair<string, XElement> sound in shared)
                if (!effects.Contains(sound.Key))
                    yield return CreateCue(theme, combat, sounds, sound.Key, sound.Value);

            if (IsDefault(theme))
                continue;
            HashSet<string> assigned = Names(combat, voices);
            foreach (string name in voiceNames)
                if (!assigned.Contains(name))
                    yield return CreateCue(theme, combat, voices, name, null);
        }
    }

    /// <summary>
    /// Identifies the shared theme using the same rules as tactical playback.
    /// </summary>
    /// <param name="theme">The selected theme record.</param>
    /// <returns>Whether this theme supplies shared effects.</returns>
    private static bool IsDefault(ContentPackEditorRecord theme) =>
        FactionThemes.IsNeutral(
            (string)theme.Element.Element(nameof(FactionTheme.FactionInstanceID))
        );

    /// <summary>
    /// Collects the names that already have an entry on a theme.
    /// </summary>
    /// <param name="combat">The tactical settings.</param>
    /// <param name="bank">The sound or voice bank.</param>
    /// <returns>The declared names, matched exactly as in playback.</returns>
    private static HashSet<string> Names(XElement combat, string bank) =>
        combat
            .Elements(bank)
            .Elements("Cue")
            .Select(ContentEditorAudioFiles.CueName)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Copies a shared effect or prepares an empty cue outside the theme until its first edit.
    /// </summary>
    /// <param name="theme">The owning faction theme.</param>
    /// <param name="combat">The existing or detached tactical settings.</param>
    /// <param name="bank">The sound or voice collection.</param>
    /// <param name="name">The cue requested by playback.</param>
    /// <param name="shared">Default effect variants to copy when editing a faction.</param>
    /// <returns>A field that participates in the ordinary list import and undo flow.</returns>
    private static ContentPackEditorField CreateCue(
        ContentPackEditorRecord theme,
        XElement combat,
        string bank,
        string name,
        XElement shared
    )
    {
        XElement paths = shared == null ? new("Paths") : new(shared);
        XElement cue = new("Cue", new XAttribute("Name", name), paths);
        XElement collection = new(bank, cue);
        return ContentPackEditorField.CombatCue(
            theme,
            paths,
            () =>
            {
                if (combat.Parent == null)
                    theme.Element.Add(combat);
                XElement owner = combat.Element(bank);
                if (owner == null)
                    combat.Add(collection);
                else if (cue.Parent != owner)
                {
                    cue.Remove();
                    owner.Add(cue);
                }
            }
        );
    }
}
