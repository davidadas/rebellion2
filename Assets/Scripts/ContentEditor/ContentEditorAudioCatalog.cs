using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;
using static ContentEditorAudioGroup;

/// <summary>
/// Projects the effective audio assignments and the files supplied at advisor audio roots.
/// One resolver serves the whole selection, including the folder entries without named cues.
/// </summary>
internal sealed class ContentEditorAudioCatalog
{
    internal const string Music = "Music";
    internal const string Effects = "Sound effects";
    internal const string Voices = "Voice lines";

    private readonly ContentPackEditorProject _project;
    private readonly ContentFileResolver _resolver;
    private ILookup<string, ContentPackEditorRecord> _subjects;
    private readonly Dictionary<string, string> _resolved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _revisions = new(StringComparer.Ordinal);
    private ContentEditorAudioFiles _files;
    private ContentEditorAudioFiles Files => _files ??= ContentEditorAudioFiles.Current(_project);

    /// <summary>
    /// Captures the working project's current content layers for a single projection.
    /// </summary>
    /// <param name="project">The project whose audio will be displayed.</param>
    internal ContentEditorAudioCatalog(ContentPackEditorProject project)
    {
        _project = project;
        try
        {
            _resolver = project.CreateResolver();
        }
        catch (ContentPackNotFoundException)
        {
            // A failed reopen leaves the current documents available for editing.
            // Keep their assignments visible without guessing at a replacement pack.
            _resolver = null;
        }
    }

    /// <summary>
    /// Determines the tab that owns an audio field, independently of its storage shape.
    /// </summary>
    /// <param name="field">An audio field from the pack, a theme or a unit.</param>
    /// <returns>The editor tab caption.</returns>
    internal static string Section(ContentPackEditorField field) =>
        field.IsRecording
            ? field.RecordingGroup == VoiceResponses
                ? Voices
                : Effects
            : field.Group == nameof(FactionTheme.StrategyMusic)
            || field.MemberName.EndsWith("MusicPath", StringComparison.Ordinal)
                ? Music
                : field.Group
                    is nameof(FactionTheme.StrategyAdvisor)
                        or nameof(FactionTheme.StrategyBriefing)
                        or "VoiceSet"
                || field.Container?.Parent?.Name == "VoiceSet"
                    ? Voices
                    : Effects;

    /// <summary>
    /// Collects clips in presentation order and keeps directory-only files reachable.
    /// </summary>
    /// <param name="fields">The audio fields in the active section.</param>
    /// <returns>Assignments, ordered variants, and remaining files grouped by use.</returns>
    internal IReadOnlyList<ContentEditorAudioClip> GetClips(
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        List<ContentEditorAudioClip> clips = new();
        HashSet<string> named = new(_project.FilePathComparer);
        foreach (ContentPackEditorField field in fields)
        {
            if (field.IsMediaDirectory || field.IsInactiveAdvisorAssignment)
                continue;
            foreach (ContentEditorAudioClip clip in GetFieldClips(field))
            {
                if (clip.FilePath != null)
                    named.Add(clip.FilePath);
                clips.Add(clip);
            }
        }
        foreach (ContentPackEditorField field in fields.Where(field => field.IsMediaDirectory))
        {
            if (_resolver == null)
                break;
            foreach (string root in field.Values.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                IEnumerable<string> files;
                try
                {
                    files = _resolver.EnumerateFileAddresses(root);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                foreach (
                    string file in files.Where(file =>
                        field.MediaExtensions.Contains(
                            Path.GetExtension(file),
                            StringComparer.OrdinalIgnoreCase
                        )
                    )
                )
                {
                    ContentEditorAudioClip clip = Resolve(field, -1, file, null);
                    if (clip.FilePath != null && named.Add(clip.FilePath))
                        clips.Add(clip);
                }
            }
        }
        return clips.OrderBy(clip => clip.Category).ToArray();
    }

    /// <summary>
    /// Projects one field without collapsing duplicate or intentionally empty slots.
    /// </summary>
    /// <param name="field">The owning scalar or collection.</param>
    /// <returns>One row per stored value or a placeholder for an empty collection.</returns>
    internal IEnumerable<ContentEditorAudioClip> GetFieldClips(ContentPackEditorField field)
    {
        IReadOnlyList<string> values = field.Values;
        bool overridden = field.CanResetToDefault;
        string[] inherited =
            field.IsList && overridden
                ? field.Document.GetInheritedList(field)
                : Array.Empty<string>();
        // Lists are stored as values without item IDs. A length change makes slot pairing ambiguous.
        bool lengthChanged = field.IsList && overridden && inherited.Length != values.Count;
        if (values.Count == 0 && !field.IsFixedCue)
            yield return Resolve(field, -1, null, null, lengthChanged);
        for (int i = 0; i < values.Count; i++)
        {
            if (field.IsFixedCue && string.IsNullOrWhiteSpace(values[i]))
                continue;
            string address = string.IsNullOrWhiteSpace(values[i])
                ? null
                : field.GetMediaAddress(values[i]);
            string previous = field.IsList
                ? inherited.Length == values.Count && inherited[i] != values[i]
                    ? inherited[i]
                    : null
                : overridden
                    ? field.Document.GetInheritedRecordMember(field.Container, field.MemberName)
                    : null;
            yield return Resolve(field, field.IsList ? i : -1, address, previous, lengthChanged);
        }
    }

    /// <summary>
    /// Resolves authored values through the same extension order as playback.
    /// </summary>
    /// <param name="field">The owning field.</param>
    /// <param name="index">The stored position, or minus one for a scalar or empty list.</param>
    /// <param name="address">The logical audio address.</param>
    /// <param name="previous">The inherited assignment at this position, if different.</param>
    /// <param name="lengthChanged">Whether the inherited list has a different length.</param>
    /// <returns>The effective clip, including missing and silent entries.</returns>
    private ContentEditorAudioClip Resolve(
        ContentPackEditorField field,
        int index,
        string address,
        string previous,
        bool lengthChanged = false
    )
    {
        address = address?.Trim().Replace('\\', '/');
        string file = address == null ? null : FindRecording(address, field);
        bool application = address?.StartsWith("Application/", StringComparison.Ordinal) == true;
        bool local = IsLocal(address, file);
        bool fileOverride =
            local && _resolver.ResolveFileLayers(address, field.MediaExtensions).Count > 1;
        (ContentEditorAudioGroup group, string cue) = Describe(field, index, address);
        string heading = Heading(field, group, cue);
        string source =
            file == null
                ? address == null
                    ? ""
                    : _resolver == null
                        ? "Missing pack"
                        : "Missing"
                : local
                    ? _project.Mod == null
                        ? "This pack"
                        : "This mod"
                    : application
                    && file.StartsWith(
                        Path.Combine(_project.ContentRootPath, "Application")
                            + Path.DirectorySeparatorChar,
                        StringComparison.Ordinal
                    )
                        ? "Included with the application"
                        : "Inherited recording";
        // Restoring an assignment changes only its XML. Restoring a recording removes the
        // local file, even when this row's Replace action would edit just one assignment.
        bool restoresFile = fileOverride && previous == null;
        (IReadOnlyList<string> owners, string requiredBy) = restoresFile
            ? Files.RestoreImpact(_resolver, field, address, file)
            : (ReplacementOwners(field, address, file), null);
        return new ContentEditorAudioClip(
            field,
            index,
            group,
            heading,
            cue,
            address,
            file,
            source,
            local,
            lengthChanged,
            fileOverride,
            previous,
            owners,
            requiredBy,
            local && (field.IsNamedRecording || restoresFile) ? Revision(file) : null
        );
    }

    /// <summary>
    /// Checks whether the working layer supplies an effective audio file.
    /// </summary>
    /// <param name="address">The scoped playback address.</param>
    /// <param name="file">The resolved file, if available.</param>
    /// <returns>Whether the file is under the project's corresponding media root.</returns>
    private bool IsLocal(string address, string file)
    {
        if (file == null)
            return false;
        string root = address.StartsWith("Application/", StringComparison.Ordinal)
            ? ContentEditorPaths.ApplicationRoot(_project)
            : _project.PackRootPath;
        string relative = Path.GetRelativePath(root, file);
        return !Path.IsPathRooted(relative)
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>
    /// Observes each directly editable local recording once per list, including shared files.
    /// </summary>
    /// <param name="file">The local recording the user can replace or restore.</param>
    /// <returns>The revision to check against the undo snapshot.</returns>
    private string Revision(string file)
    {
        if (!_revisions.TryGetValue(file, out string revision))
            _revisions[file] = revision = ContentEditorAssetChange.FileRevision(file);
        return revision;
    }

    /// <summary>
    /// Resolves each candidate spelling once while building the current list.
    /// </summary>
    /// <param name="address">The normalized address.</param>
    /// <param name="field">The recording field defining extension priority.</param>
    /// <returns>The effective file, or null if the assignment needs repair.</returns>
    internal string FindRecording(string address, ContentPackEditorField field)
    {
        if (!_resolved.TryGetValue(address, out string file))
        {
            file = ContentEditorAudioFiles.FindRecording(_resolver, address, field.MediaExtensions);
            _resolved[address] = file;
        }
        return file;
    }

    /// <summary>
    /// Counts the assignments that will select this recording after replacement.
    /// </summary>
    /// <param name="field">The assignment and its cross-page usage index.</param>
    /// <param name="address">The normalized playback address.</param>
    /// <param name="file">The physical recording selected by playback.</param>
    /// <returns>The affected assignments, including repeated uses by one owner.</returns>
    private IReadOnlyList<string> ReplacementOwners(
        ContentPackEditorField field,
        string address,
        string file
    )
    {
        if (address == null || !field.IsNamedRecording)
            return Array.Empty<string>();
        IReadOnlyList<(string Address, string Owner)> candidates = Files.Uses(address);
        string target = null;
        List<string> owners = new();
        foreach ((string use, string owner) in candidates)
        {
            if (use != address)
            {
                if (_resolver == null)
                    continue;
                string extension = Path.GetExtension(file);
                target ??= ContentEditorAudioFiles.RecordingPath(_project, address, extension);
                if (target == null)
                    continue;
                string candidate = ContentEditorAudioFiles.FindRecording(
                    _resolver,
                    use,
                    field.MediaExtensions,
                    target,
                    _project.FilePathComparer
                );
                if (!_project.FilePathComparer.Equals(candidate, target))
                    continue;
            }
            owners.Add(owner);
        }
        return owners;
    }

    /// <summary>
    /// Maps the authored purpose to a heading and cue without exposing XML path names.
    /// </summary>
    /// <param name="field">The displayed assignment.</param>
    /// <param name="index">The original slot in the owning list.</param>
    /// <param name="address">The effective audio address.</param>
    /// <returns>The heading and the cue label.</returns>
    private (ContentEditorAudioGroup Group, string Cue) Describe(
        ContentPackEditorField field,
        int index,
        string address
    )
    {
        string member = field.MemberName;
        if (field.IsRecording)
            return (field.RecordingGroup, field.Caption);
        if (field.IsMediaDirectory)
            return (
                field.Group == nameof(FactionTheme.StrategyBriefing)
                    ? OtherBriefingFiles
                    : OtherAdvisorFiles,
                FileLabel(address)
            );
        if (field.Group == nameof(FactionTheme.StrategyBriefing))
            return (
                CampaignBriefing,
                field.Container.Element("Label")?.Value ?? FileLabel(address)
            );
        if (field.Group == nameof(FactionTheme.StrategyAdvisor))
            return AdvisorCue(field);
        if (field.IsTacticalCue)
        {
            string name = (
                (string)field.Container.Attribute(nameof(TacticalCombatCue.Name))
            )?.Trim();
            bool voice = field.Container.Parent?.Name == nameof(SpaceCombatTheme.VoiceSet);
            return (
                voice || Enum.TryParse(name, out TacticalCombatSound _) ? SpaceCombat : OtherCues,
                GeneratedLabel(name ?? field.Caption)
            );
        }
        if (field.Group == "VoiceSet")
            return (VoiceResponses, field.Caption);
        if (field.IsStrategyPlaylist)
        {
            ContentEditorAudioGroup situation = SerializationMetadata.GetMemberIdentity(
                typeof(StrategyMusicTheme),
                member
            ) switch
            {
                nameof(StrategyMusicTheme.StrongAdvantageTrackPaths) => FarAheadOnPlanets,
                nameof(StrategyMusicTheme.AdvantageTrackPaths) => AheadOnPlanets,
                nameof(StrategyMusicTheme.DisadvantageTrackPaths) => BehindOnPlanets,
                _ => BackgroundMusic,
            };
            return (situation, index < 0 ? "No tracks" : "Track " + (index + 1));
        }
        return member switch
        {
            "MainMenuMusicPath" => (MainMenu, "Menu theme"),
            "BattleMusicPath" => (BeforeBattle, "Battle alert"),
            "ResultMusicPath" => (AfterBattle, "Default result"),
            "ResultVictoryMusicPath" => (AfterBattle, "Victory"),
            "ResultDefeatMusicPath" => (AfterBattle, "Defeat"),
            "ResultDrawMusicPath" => (AfterBattle, "Draw"),
            "PlanetWindowOpenSoundPath" => (PlanetWindow, "Open"),
            "PlanetWindowExpandSoundPath" => (PlanetWindow, "Expand"),
            "PlanetWindowCollapseSoundPath" => (PlanetWindow, "Collapse"),
            "PlanetWindowMinimizeSoundPath" => (PlanetWindow, "Minimize"),
            "ScrapRetireSoundPath" => (ConfirmationDialogs, "Scrap or retire"),
            "StopConstructionSoundPath" => (ConfirmationDialogs, "Stop construction"),
            "FiringSoundPaths" => (Weapons, "Firing sound"),
            "ShieldImpactSoundPaths" => (Weapons, "Shield impact"),
            "HullImpactSoundPaths" => (Weapons, "Hull impact"),
            _ => (Other, field.Caption),
        };
    }

    /// <summary>
    /// Displays the notification trigger and subject even when different assignments share a file.
    /// </summary>
    /// <param name="field">The advisor animation's recording.</param>
    /// <returns>The speaker and trigger, or the individual order response.</returns>
    private (ContentEditorAudioGroup Group, string Cue) AdvisorCue(ContentPackEditorField field)
    {
        XElement animation = field.Container;
        XElement notification = animation.Parent;
        if (notification?.Name != nameof(StrategyAdvisorNotificationTheme))
            return (AdvisorResponses, GeneratedLabel(animation.Name.LocalName));

        string condition = (string)
            notification.Element(nameof(StrategyAdvisorNotificationTheme.SubjectNotification));
        string subject = (string)
            notification.Element(nameof(StrategyAdvisorNotificationTheme.SubjectTypeID));
        string name =
            string.IsNullOrEmpty(condition) || condition == "None"
                ? (string)
                    notification.Element(nameof(StrategyAdvisorNotificationTheme.NotificationType))
                : condition;
        string cue = GeneratedLabel(name ?? field.Caption);
        if (!string.IsNullOrEmpty(subject))
        {
            _subjects ??= _project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == nameof(Officer))
                .ToLookup(record => record.ID, StringComparer.Ordinal);
            string display = _subjects[subject].FirstOrDefault()?.Name ?? subject;
            cue += " · " + display;
        }
        return (
            animation.Name == nameof(StrategyAdvisorNotificationTheme.Droid)
                ? DroidNotifications
                : ProtocolNotifications,
            cue
        );
    }

    /// <summary>
    /// Groups tactical effects by cue and voice orders by the requested task force or fighter group.
    /// </summary>
    /// <param name="field">The setting that owns the recording.</param>
    /// <param name="group">The playback category.</param>
    /// <param name="cue">The recording label before any variant number.</param>
    /// <returns>The caption for the selector and heading.</returns>
    private static string Heading(
        ContentPackEditorField field,
        ContentEditorAudioGroup group,
        string cue
    )
    {
        if (field.IsRecording)
            return field.Group;
        if (group != SpaceCombat)
            return ContentPackEditorField.FormatName(
                group == Other ? field.Group : group.ToString()
            );
        if (field.Container.Parent?.Name == nameof(SpaceCombatTheme.SoundEffects))
            return cue;
        string name =
            (string)field.Container.Attribute(nameof(TacticalCombatCue.Name)) ?? string.Empty;
        Match prefix = Regex.Match(
            name,
            @"^(TaskForce[0-9]+|(?:Red|Blue|Green|Gold)Group|AttackRun|DeathStar)"
        );
        return prefix.Success ? GeneratedLabel(prefix.Value) : "Fleet and ship reports";
    }

    /// <summary>
    /// Separates a trailing number in a generated cue without changing authored captions.
    /// </summary>
    /// <param name="name">The field name or file stem.</param>
    /// <returns>The cue shown in the library.</returns>
    private static string GeneratedLabel(string name) =>
        Regex.Replace(ContentPackEditorField.FormatName(name), @"(?<=\p{L})(?=\d)", " ");

    /// <summary>
    /// Formats a named file when no explicit briefing label exists.
    /// </summary>
    /// <param name="address">The logical clip address.</param>
    /// <returns>The readable file stem.</returns>
    private static string FileLabel(string address) =>
        address == null
            ? "Voice line"
            : GeneratedLabel(
                Path.GetFileNameWithoutExtension(address).Replace('-', ' ').Replace('_', ' ')
            );
}
