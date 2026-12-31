using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game.Factions;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Scripting;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

/// <summary>
/// Indexes recordings whose address belongs to the application or to gameplay data.
/// These rows replace a file at its existing address without editing its owners.
/// </summary>
internal sealed class ContentEditorAudioFiles
{
    private static readonly (
        string Page,
        string Group,
        string Caption,
        string Address
    )[] _applicationRecordings =
    {
        ("main-menu", "Menu controls", "Selection", ApplicationSounds.Select),
        ("main-menu", "Menu controls", "Galaxy size", ApplicationSounds.GalaxySizeSelect),
        (
            "main-menu",
            "Menu controls",
            "Faction selection and exit",
            ApplicationSounds.FactionSelect
        ),
        ("main-menu", "Menu controls", "Multiplayer", ApplicationSounds.MultiplayerSelect),
        ("main-menu", "Departure", "Hyperspace jump", ApplicationSounds.HyperspaceJump),
        ("loading", "Shuttle", "Reactor", ApplicationSounds.ShuttleReactor),
        ("strategy", "Shared controls", "Chat received", ApplicationSounds.ChatReceived),
        ("strategy", "Shared controls", "Button press", ApplicationSounds.ControlPress),
        ("strategy", "Sector window", "Open", ApplicationSounds.SectorWindowOpen),
        ("strategy", "Sector window", "Close", ApplicationSounds.SectorWindowClose),
        ("strategy", "Galactic information", "Open", ApplicationSounds.GalacticInformationOpen),
        (
            "strategy",
            "Galactic information",
            "Button press",
            ApplicationSounds.GalacticInformationControl
        ),
        ("strategy", "Battle reports", "Orbital bombardment", ApplicationSounds.OrbitalBombardment),
        ("strategy", "Battle reports", "Planetary assault", ApplicationSounds.PlanetaryAssault),
    };

    private readonly Dictionary<string, List<(string Address, string Owner)>> _uses = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly (ContentPackEditorCatalog Catalog, int Revision)[] _sources;
    private readonly List<(string Page, ContentPackEditorField Field)> _rows = new();
    private readonly Dictionary<(string Group, string Address), HashSet<string>> _weapons = new();
    private readonly HashSet<(string Group, string Caption, string Address)> _eventRows = new();
    private readonly Dictionary<string, string> _advisorRoots = new(StringComparer.Ordinal);
    private readonly ContentPackEditorRecord _pack;
    private readonly bool _presentationOnly;

    internal IReadOnlyList<ContentPackEditorField> ThemeFields { get; }

    /// <summary>
    /// Collects the shared screen cues and their other uses before building the audio pages.
    /// </summary>
    /// <param name="pack">The owning project manifest.</param>
    /// <param name="themes">The active faction and default themes.</param>
    /// <param name="catalogs">The records resolved for the selected pack.</param>
    /// <param name="factions">Display names indexed by faction ID.</param>
    /// <param name="presentationOnly">Whether gameplay assignments are read-only.</param>
    internal ContentEditorAudioFiles(
        ContentPackEditorRecord pack,
        IReadOnlyList<ContentPackEditorRecord> themes,
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyDictionary<string, string> factions,
        bool presentationOnly
    )
    {
        _pack = pack;
        _presentationOnly = presentationOnly;
        _sources = catalogs.Select(catalog => (catalog, catalog.Revision)).ToArray();
        foreach (ContentPackEditorRecord theme in themes)
        {
            string id = (string)theme.Element.Element(nameof(FactionTheme.FactionInstanceID));
            string root = (string)
                theme
                    .Element.Element(nameof(FactionTheme.StrategyAdvisor))
                    ?.Element(nameof(StrategyAdvisorTheme.AudioRoot));
            if (!FactionThemes.IsNeutral(id) && !string.IsNullOrWhiteSpace(root))
                _advisorRoots.TryAdd(id, root);
        }
        ContentPackEditorField[] themeAudio = themes
            .SelectMany(theme => theme.GetFields())
            .Where(field => field.MediaType == ContentPackEditorMediaType.Audio)
            .ToArray();
        ThemeFields = themeAudio
            .Where(IsPlayableCue)
            .Where(field =>
                !field.IsFixedCue || field.Values.Any(value => !string.IsNullOrWhiteSpace(value))
            )
            .ToArray();
        foreach (
            (string Page, ContentPackEditorField Field) row in ApplicationRecordings(pack, catalogs)
        )
        {
            RecordUse(row.Field.Value, row.Field.Group + " · " + row.Field.Caption);
            _rows.Add(row);
        }

        foreach (ContentPackEditorRecord record in catalogs.SelectMany(catalog => catalog.Records))
            AddRecord(record, factions);

        foreach (KeyValuePair<(string Group, string Address), HashSet<string>> pair in _weapons)
        {
            string caption = string.Join(
                " / ",
                pair.Value.OrderBy(name => name, StringComparer.Ordinal)
            );
            AddRow(
                "weapons",
                pair.Key.Group,
                caption,
                pair.Key.Address,
                ContentEditorAudioGroup.Weapons
            );
        }

        // Validation also requires stored tactical cues that have no playback control.
        foreach (ContentPackEditorField field in themeAudio.Concat(pack.GetFields()))
        {
            if (
                field.MediaType != ContentPackEditorMediaType.Audio
                || field.IsMediaDirectory
                || field.IsInactiveAdvisorAssignment
            )
                continue;
            string label = field.IsTacticalCue
                ? ContentPackEditorField.FormatName(
                    (string)field.Container.Attribute("Name") ?? field.Caption
                )
                : field.Caption;
            foreach (string value in field.Values)
                if (!string.IsNullOrWhiteSpace(value))
                    RecordUse(field.GetMediaAddress(value), label);
        }
        pack.Catalog.AudioFiles = this;
    }

    /// <summary>
    /// Reuses the project-wide index while its catalogs are current. A file edit can also
    /// arrive after a field change or before the navigation tree has been built.
    /// </summary>
    /// <param name="project">The project whose current assignments govern file edits.</param>
    /// <returns>The recording index for the current catalog revisions.</returns>
    internal static ContentEditorAudioFiles Current(ContentPackEditorProject project)
    {
        IReadOnlyList<ContentPackEditorCatalog> catalogs = project.GetCatalogs();
        ContentPackEditorCatalog pack = catalogs.First(catalog => catalog.CanAddFaction);
        ContentEditorAudioFiles files = pack.AudioFiles;
        if (
            files?._sources.SequenceEqual(catalogs.Select(catalog => (catalog, catalog.Revision)))
            == true
        )
            return files;

        ContentPackEditorRecord[] themes = catalogs
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == nameof(FactionTheme))
            .ToArray();
        return new ContentEditorAudioFiles(
            pack.DocumentRecord,
            themes,
            catalogs,
            new Dictionary<string, string>(),
            false
        );
    }

    /// <summary>
    /// Looks up assignments that may select the same physical recording.
    /// </summary>
    /// <param name="address">The selected playback address.</param>
    /// <returns>The possible aliases and their owning controls.</returns>
    internal IReadOnlyList<(string Address, string Owner)> Uses(string address) =>
        _uses.TryGetValue(RecordingKey(address), out List<(string Address, string Owner)> entries)
            ? entries
            : Array.Empty<(string, string)>();

    /// <summary>
    /// Only show effects requested by gameplay. Voice names are data-driven, while
    /// effect playback uses exact enum names. TargetLocked has no gameplay trigger.
    /// </summary>
    /// <param name="field">An audio field read from a theme.</param>
    /// <returns>Whether the editor should offer this assignment for playback.</returns>
    private static bool IsPlayableCue(ContentPackEditorField field)
    {
        if (
            !field.IsTacticalCue
            || field.Container.Parent?.Name == nameof(SpaceCombatTheme.VoiceSet)
        )
            return true;
        string name = CueName(field.Container);
        return name != null
            && name != nameof(TacticalCombatSound.TargetLocked)
            && Enum.IsDefined(typeof(TacticalCombatSound), name);
    }

    /// <summary>
    /// Reads the name used by the tactical cue lookup.
    /// </summary>
    /// <param name="cue">The cue declaration.</param>
    /// <returns>The trimmed name, if declared.</returns>
    internal static string CueName(XElement cue) =>
        ((string)cue.Attribute(nameof(TacticalCombatCue.Name)))?.Trim();

    /// <summary>
    /// Groups possible aliases by filename. Only the resolver can compare their directories
    /// across layers and determine which extension wins.
    /// </summary>
    /// <param name="address">The normalized playback address.</param>
    /// <returns>The shared filename stem before optional playback suffixes.</returns>
    private static string RecordingKey(string address)
    {
        string name = Path.GetFileName(address);
        while (ContentFileResolver.IsAudioExtension(Path.GetExtension(name)))
            name = Path.GetFileNameWithoutExtension(name);
        return name;
    }

    /// <summary>
    /// Resolves a recording for display or for a pending replacement. A malformed assignment
    /// stays visible for repair without blocking other assignments that share its filename.
    /// </summary>
    /// <param name="resolver">The effective working layers, if available.</param>
    /// <param name="address">The playback address to check.</param>
    /// <param name="extensions">The playback formats in priority order.</param>
    /// <param name="replacement">The proposed override, if any.</param>
    /// <param name="pathComparer">The working volume's comparison for a proposed override.</param>
    /// <returns>The selected file or null when the address cannot play.</returns>
    internal static string FindRecording(
        ContentFileResolver resolver,
        string address,
        string[] extensions,
        string replacement = null,
        StringComparer pathComparer = null
    )
    {
        try
        {
            return replacement == null
                ? resolver?.ResolveFile(address, extensions)
                : resolver?.ResolveFileAfterChange(
                    address,
                    replacement,
                    true,
                    extensions,
                    pathComparer
                );
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Maps a playback address to the file a named replacement would write.
    /// </summary>
    /// <param name="project">The working game pack or mod.</param>
    /// <param name="address">The normalized recording address.</param>
    /// <param name="extension">The recording format for an address without a suffix.</param>
    /// <returns>The proposed local path, or null for an invalid or unscoped name.</returns>
    internal static string RecordingPath(
        ContentPackEditorProject project,
        string address,
        string extension
    )
    {
        if (
            !IsAddress(address)
            || address.Contains(':')
            || Path.GetFileName(address) is "" or "." or ".."
        )
            return null;
        string root = address.StartsWith("Application/", StringComparison.Ordinal)
            ? ContentEditorPaths.ApplicationRoot(project)
            : project.PackRootPath;
        string relative = address[(address.IndexOf('/') + 1)..];
        if (!ContentFileResolver.IsAudioExtension(Path.GetExtension(address)))
            relative += extension?.ToLowerInvariant();
        try
        {
            string target = ContentFileResolver.ResolveWithinRoot(root, relative);
            return ContentEditorPaths.Contains(root, target) ? target : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks the filesystem when two addresses differ only in case. On a case-sensitive
    /// volume the two paths can name separate recordings.
    /// </summary>
    /// <param name="left">The selected recording.</param>
    /// <param name="right">The result of resolving another assignment.</param>
    /// <returns>Whether the paths identify the same recording.</returns>
    internal static bool SameRecording(string left, string right) =>
        left != null
        && (
            left == right
            || string.Equals(left, right, StringComparison.OrdinalIgnoreCase)
                && ContentEditorPaths.Resolve(left) == ContentEditorPaths.Resolve(right)
        );

    /// <summary>
    /// Finds every use of the current file and checks whether removing it would silence another address.
    /// </summary>
    /// <param name="resolver">The effective content layers of the working project.</param>
    /// <param name="field">The selected assignment.</param>
    /// <param name="address">The selected playback address.</param>
    /// <param name="file">The local recording being restored.</param>
    /// <returns>The affected assignments and the first one without a fallback, if any.</returns>
    internal (IReadOnlyList<string> Owners, string RequiredBy) RestoreImpact(
        ContentFileResolver resolver,
        ContentPackEditorField field,
        string address,
        string file
    )
    {
        List<string> owners = new();
        string requiredBy = null;
        foreach ((string other, string owner) in Uses(address))
        {
            if (other != address)
            {
                string current = FindRecording(resolver, other, field.MediaExtensions);
                if (!SameRecording(file, current))
                    continue;
                if (
                    requiredBy == null
                    && resolver.ResolveFileAfterChange(other, current, false, field.MediaExtensions)
                        == null
                )
                    requiredBy = owner;
            }
            owners.Add(owner);
        }
        return (owners, requiredBy);
    }

    /// <summary>
    /// Supplies the same fixed application assignments for release checks as for editing.
    /// Installed sounds have no package file to validate.
    /// </summary>
    /// <param name="pack">The pack record for validation feedback.</param>
    /// <param name="catalogs">The catalogs containing the shared strategy theme.</param>
    /// <param name="resolver">The media layers being validated.</param>
    /// <returns>Overridden screen sounds with their playback addresses.</returns>
    internal static IEnumerable<ContentPackEditorField> ApplicationOverrides(
        ContentPackEditorRecord pack,
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        ContentFileResolver resolver
    )
    {
        string installed =
            Path.Combine(resolver.ContentRootPath, "Application") + Path.DirectorySeparatorChar;
        foreach (
            (string Page, ContentPackEditorField Field) row in ApplicationRecordings(pack, catalogs)
        )
        {
            ContentPackEditorField field = row.Field;
            string file = resolver.ResolveFile(field.Value, field.MediaExtensions);
            if (file?.StartsWith(installed, StringComparison.Ordinal) == false)
                yield return field;
        }
    }

    /// <summary>
    /// Gives each fixed sound the same screen and owner in the inspector and in validation.
    /// </summary>
    /// <param name="pack">The manifest that owns recordings outside the strategy theme.</param>
    /// <param name="catalogs">The catalogs containing the shared strategy theme.</param>
    /// <returns>The screen and editable field for each application recording.</returns>
    private static IEnumerable<(string Page, ContentPackEditorField Field)> ApplicationRecordings(
        ContentPackEditorRecord pack,
        IReadOnlyList<ContentPackEditorCatalog> catalogs
    )
    {
        ContentPackEditorRecord shared =
            ContentEditorPresentation.GetNeutralThemeRecord(catalogs) ?? pack;
        foreach (
            (string page, string group, string caption, string address) in _applicationRecordings
        )
        {
            ContentPackEditorRecord owner = page == "strategy" ? shared : pack;
            yield return (
                page,
                new ContentPackEditorField(
                    owner,
                    address,
                    group,
                    caption,
                    ContentEditorAudioGroup.SharedRecordings
                )
            );
        }
    }

    /// <summary>
    /// Returns file controls for one screen or use, retaining the playback order.
    /// </summary>
    /// <param name="page">The audio page key.</param>
    /// <returns>The file controls belonging to the page.</returns>
    internal IEnumerable<ContentPackEditorField> For(string page) =>
        _rows.Where(row => row.Page == page).Select(row => row.Field);

    /// <summary>
    /// Captures existing recordings on gameplay records without offering new gameplay assignments.
    /// </summary>
    /// <param name="record">The gameplay record to inspect.</param>
    /// <param name="factions">Faction labels for keyed message recordings.</param>
    private void AddRecord(
        ContentPackEditorRecord record,
        IReadOnlyDictionary<string, string> factions
    )
    {
        XElement source = record.Element;
        switch (record.Kind)
        {
            case nameof(CapitalShip):
            case nameof(Starfighter):
                AddWeapons(record);
                break;
            case nameof(Officer):
                if (source.Element(nameof(Officer.VoiceSet)) is XElement voices)
                    AddVoices("officers", record.Name, voices);
                break;
            case nameof(Faction):
                foreach (
                    XElement message in source
                        .Elements(nameof(Faction.Messages))
                        .Descendants(nameof(Message))
                )
                {
                    string owner =
                        record.Name + " · " + (string)message.Element(nameof(Message.Title));
                    RecordUse((string)message.Element(nameof(Message.BackgroundAudioPath)), owner);
                    RecordUse((string)message.Element(nameof(Message.OfficerVoicePath)), owner);
                }
                break;
            case nameof(MessageDefinition):
                Add(
                    "messages",
                    "Default",
                    record.Name,
                    (string)source.Element(nameof(MessageDefinition.BackgroundAudioPath))
                );
                foreach (
                    XElement entry in source
                        .Elements(nameof(MessageDefinition.BackgroundAudioPaths))
                        .Elements("Entry")
                )
                {
                    string id = (string)entry.Element("Key") ?? string.Empty;
                    Add(
                        "messages",
                        factions.GetValueOrDefault(id, id),
                        record.Name,
                        (string)entry.Element("Value")
                    );
                }
                Add(
                    "messages",
                    "Officer voices",
                    record.Name,
                    (string)source.Element(nameof(MessageDefinition.OfficerVoicePath)),
                    voice: true
                );
                break;
            case nameof(GameEvent):
                AddEvent(record, factions);
                break;
        }
    }

    /// <summary>
    /// Collects explicit event recordings, including those delivered by nested actions.
    /// Presets and bindings resolve at runtime and have no file on the action itself.
    /// </summary>
    /// <param name="record">The event owning the action tree.</param>
    /// <param name="factions">Faction labels for messages with fixed recipients.</param>
    private void AddEvent(
        ContentPackEditorRecord record,
        IReadOnlyDictionary<string, string> factions
    )
    {
        string group =
            record.Name == record.ID && record.ID.Contains('_')
                ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
                    record.ID.Replace('_', ' ').ToLowerInvariant()
                )
                : record.Name;
        foreach (XElement action in record.Element.Descendants())
        {
            switch (action.Name.LocalName)
            {
                case "VoiceSet":
                case "SetOfficerVoiceSet":
                    AddVoices("events", group, action);
                    break;
                case nameof(SendMessageAction.BackgroundAudio):
                case nameof(SendMessageAction.OfficerVoice):
                    bool voice = action.Name.LocalName == nameof(SendMessageAction.OfficerVoice);
                    string caption = voice ? "Officer voice" : "Message background";
                    XElement message = action.Parent;
                    string recipient = (string)
                        message.Attribute(nameof(SendMessageAction.RecipientFactionInstanceID));
                    if (
                        string.IsNullOrWhiteSpace(
                            (string)
                                message.Attribute(nameof(SendMessageAction.RecipientFactionBinding))
                        )
                        && !string.IsNullOrWhiteSpace(recipient)
                        && factions.TryGetValue(recipient, out string faction)
                    )
                        caption += " · " + faction;
                    Add("events", group, caption, Member(action, "Path"), voice);
                    break;
                case "TriggerDuel":
                    Add("events", group, "Duel", Member(action, "AudioPath"));
                    break;
                case nameof(AdvisorNotification.Droid):
                case nameof(AdvisorNotification.Protocol):
                    AddAdvisorRecording(group, action);
                    break;
            }
        }
    }

    /// <summary>
    /// Indexes an event's explicit advisor path or its clip under the recipient's audio root.
    /// A bound recipient can use any configured faction root. Protect each distinct file once
    /// without offering a single replacement target for an unresolved recipient.
    /// </summary>
    /// <param name="group">The event owning the announcement.</param>
    /// <param name="cue">The authored advisor animation.</param>
    private void AddAdvisorRecording(string group, XElement cue)
    {
        string path = Member(cue, nameof(AdvisorAnimation.AudioPath));
        string caption = cue.Name.LocalName;
        if (string.IsNullOrWhiteSpace(path))
        {
            string name = Member(cue, nameof(AdvisorAnimation.Audio));
            if (string.IsNullOrWhiteSpace(name) || cue.Parent?.Parent is not XElement message)
                return;
            string recipient = Member(
                message,
                nameof(SendMessageAction.RecipientFactionInstanceID)
            );
            string binding = Member(message, nameof(SendMessageAction.RecipientFactionBinding));
            path = StrategyAdvisorTheme.ResolveAudioPath(null, name);
            if (!IsAddress(path) && !string.IsNullOrWhiteSpace(binding))
            {
                foreach (
                    string candidate in _advisorRoots
                        .Values.Select(root => StrategyAdvisorTheme.ResolveAudioPath(root, name))
                        .Distinct(StringComparer.Ordinal)
                )
                    RecordUse(candidate, group + " · " + caption);
                return;
            }
            if (
                !IsAddress(path)
                && recipient != null
                && _advisorRoots.TryGetValue(recipient, out string root)
            )
                path = StrategyAdvisorTheme.ResolveAudioPath(root, name);
        }
        Add("events", group, caption, path, voice: true);
    }

    /// <summary>
    /// Reads an action argument in either of the supported serialized forms.
    /// </summary>
    /// <param name="node">The event argument owner.</param>
    /// <param name="member">The serialized member name.</param>
    /// <returns>The authored value or null when the member is absent.</returns>
    private static string Member(XElement node, string member) =>
        (string)node.Attribute(member) ?? (string)node.Element(member);

    /// <summary>
    /// Includes only existing officer recordings. Adding a response changes gameplay data.
    /// </summary>
    /// <param name="page">The page owning the voice set.</param>
    /// <param name="group">The officer or event name.</param>
    /// <param name="voices">The ordered response lists.</param>
    private void AddVoices(string page, string group, XElement voices)
    {
        foreach (XElement response in voices.Elements())
        {
            string label = ContentPackEditorField.FormatName(response.Name.LocalName);
            foreach (XElement path in response.Elements("Path"))
                Add(page, group, label, path.Value, voice: true);
        }
    }

    /// <summary>
    /// Indexes the three playback lists directly. Building all ship inspectors here would
    /// construct every unrelated hardpoint, component and ship field on project open.
    /// </summary>
    /// <param name="record">The ship or fighter supplying the sound banks.</param>
    private void AddWeapons(ContentPackEditorRecord record)
    {
        foreach (XElement list in record.Element.Descendants())
        {
            string group = list.Name.LocalName switch
            {
                nameof(WeaponBank.FiringSoundPaths) => "Firing",
                nameof(ProjectileData.ShieldImpactSoundPaths) => "Shield impacts",
                nameof(ProjectileData.HullImpactSoundPaths) => "Hull impacts",
                _ => null,
            };
            if (group == null)
                continue;
            XElement weapon = list.Ancestors()
                .FirstOrDefault(parent => parent.Name.LocalName is "Bank" or "Superlaser");
            string type =
                (string)weapon?.Element(nameof(WeaponBank.WeaponType))
                ?? (string)weapon?.Attribute("BankID")
                ?? weapon?.Name.LocalName;
            if (string.IsNullOrWhiteSpace(type))
                continue;
            string label = ContentPackEditorField.FormatName(type);
            string use = record.Name + " · " + label;
            foreach (XElement path in list.Elements("Path"))
            {
                string address = path.Value.Trim().Replace('\\', '/');
                if (!IsAddress(address))
                    continue;
                RecordUse(address, use);
                if (!_presentationOnly)
                    continue;
                if (!_weapons.TryGetValue((group, address), out HashSet<string> names))
                    _weapons.Add((group, address), names = new(StringComparer.Ordinal));
                names.Add(label);
            }
        }
    }

    /// <summary>
    /// Recognizes the two media scopes supported by the content resolver.
    /// </summary>
    /// <param name="address">A configured recording path.</param>
    /// <returns>Whether this assignment has a concrete file address.</returns>
    private static bool IsAddress(string address) =>
        address?.StartsWith("Pack/", StringComparison.Ordinal) == true
        || address?.StartsWith("Application/", StringComparison.Ordinal) == true;

    /// <summary>
    /// Indexes each authored use while keeping repeated branches of the same event on one row.
    /// </summary>
    /// <param name="page">The owning audio page.</param>
    /// <param name="group">The recording's table heading.</param>
    /// <param name="caption">The use displayed on the row.</param>
    /// <param name="address">The existing playback address.</param>
    /// <param name="voice">Whether the recording belongs on the voice tab.</param>
    private void Add(string page, string group, string caption, string address, bool voice = false)
    {
        address = address?.Trim().Replace('\\', '/');
        if (!IsAddress(address))
            return;
        RecordUse(address, group + " · " + caption);
        if (!_presentationOnly)
            return;
        if (page == "events" && !_eventRows.Add((group, caption, address)))
            return;
        AddRow(
            page,
            group,
            caption,
            address,
            voice
                ? ContentEditorAudioGroup.VoiceResponses
                : ContentEditorAudioGroup.SharedRecordings
        );
    }

    /// <summary>
    /// Counts every assignment, including multiple weapons that use the same recording.
    /// </summary>
    /// <param name="address">The shared content address.</param>
    /// <param name="label">The searchable recording owner.</param>
    private void RecordUse(string address, string label)
    {
        if (string.IsNullOrWhiteSpace(address))
            return;
        address = address.Trim().Replace('\\', '/');
        string key = RecordingKey(address);
        if (!_uses.TryGetValue(key, out List<(string Address, string Owner)> entries))
            _uses.Add(key, entries = new());
        entries.Add((address, label));
    }

    /// <summary>
    /// Binds a gameplay recording to the pack file controls.
    /// </summary>
    /// <param name="page">The audio page key.</param>
    /// <param name="group">The table heading.</param>
    /// <param name="caption">The recording's display label.</param>
    /// <param name="address">The fixed playback address.</param>
    /// <param name="category">The recording's playback category.</param>
    private void AddRow(
        string page,
        string group,
        string caption,
        string address,
        ContentEditorAudioGroup category
    )
    {
        _rows.Add((page, new ContentPackEditorField(_pack, address, group, caption, category)));
    }
}
