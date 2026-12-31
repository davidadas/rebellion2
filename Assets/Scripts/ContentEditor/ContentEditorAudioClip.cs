using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>
/// Audio categories with a stable identity independent of the wording in the inspector.
/// </summary>
internal enum ContentEditorAudioGroup
{
    Other,
    BackgroundMusic,
    FarAheadOnPlanets,
    AheadOnPlanets,
    BehindOnPlanets,
    CampaignBriefing,
    AdvisorResponses,
    DroidNotifications,
    ProtocolNotifications,
    OtherAdvisorFiles,
    OtherBriefingFiles,
    SpaceCombat,
    VoiceResponses,
    MainMenu,
    BeforeBattle,
    AfterBattle,
    OtherCues,
    PlanetWindow,
    ConfirmationDialogs,
    Weapons,
    SharedRecordings,
}

/// <summary>
/// One resolved audio assignment. The index is the stored slot, including silent and repeated entries.
/// </summary>
internal sealed class ContentEditorAudioClip
{
    internal ContentPackEditorField Field { get; }
    internal int Index { get; }
    private readonly string _searchText;

    internal ContentEditorAudioGroup Category { get; }
    internal string Group { get; }
    internal string Cue { get; }
    internal string CueHelp { get; }
    internal string CueName { get; }
    internal string ListName { get; }
    internal string Address { get; }
    internal string FilePath { get; }
    internal string Source { get; }
    internal IReadOnlyList<string> Owners { get; }
    internal int SharedUses => Owners.Count;
    internal bool ReplacesSharedFile => IsNamedFile && SharedUses > 1;
    internal bool RestoresSharedFile => CanRestore && InheritedValue == null && SharedUses > 1;
    internal bool Missing => FilePath == null && Address != null;

    // An inherited tactical effect is detached until an edit adds a faction-specific cue.
    internal bool UsesDefault =>
        Field.IsTacticalCue && IsSlot && Field.Container.Parent?.Parent == null;

    internal string Status =>
        Missing ? Source
        : UsesDefault ? "Default"
        : ReplacesSharedFile ? $"Affects {SharedUses}"
        : RestoresSharedFile ? $"Shared ({SharedUses})"
        : OverridesFile || InheritedValue != null ? "Changed"
        : LocalFile ? "Local"
        : ListLengthChanged ? "List edited"
        : string.Empty;
    internal string FileDetails =>
        Address == null
            ? null
            : (
                UsesDefault ? "Uses Default. Editing here changes this faction only.\n"
                : ReplacesSharedFile || RestoresSharedFile
                    ? $"{SharedAction} this file affects {SharedUses} assignments.\n" + SharedOwners
                : string.Empty
            )
                + Source
                + "\n"
                + Address
                + (
                    RequiredBy == null
                        ? string.Empty
                        : $"\nCannot restore. {RequiredBy} needs this file."
                );
    private string SharedAction =>
        ReplacesSharedFile && RestoresSharedFile ? "Replacing or restoring"
        : ReplacesSharedFile ? "Replacing"
        : "Restoring";
    private string SharedOwners
    {
        get
        {
            string[] owners = Owners.Distinct().ToArray();
            const int visibleOwners = 4;
            return string.Join("\n", owners.Take(visibleOwners))
                + "\n"
                + (
                    owners.Length > visibleOwners
                        ? $"And {owners.Length - visibleOwners} more\n"
                        : string.Empty
                );
        }
    }
    internal bool LocalFile { get; }
    internal string LocalRevision { get; }
    internal bool Local =>
        !UsesDefault && (LocalFile || InheritedValue != null || ListLengthChanged);
    internal bool ListLengthChanged { get; }
    internal bool OverridesFile { get; }
    internal string InheritedValue { get; }
    internal bool IsTrack => Field.IsStrategyPlaylist;
    internal bool IsSlot => Field.IsList && Index >= 0;
    internal bool CanRemove => IsSlot && !Field.IsFixedCue && !Field.IsOnlyRequiredAudioClip;
    internal bool HasListHeading =>
        IsTrack
        || !Field.IsFixedCue
            && Category == ContentEditorAudioGroup.SpaceCombat
            && Field.Container.Parent?.Name == "SoundEffects";
    internal bool CanAppend => IsSlot && !Field.IsFixedCue && !HasListHeading;
    internal string RequiredBy { get; }
    internal bool CanRestore =>
        !UsesDefault && (InheritedValue != null || OverridesFile && RequiredBy == null);
    internal bool CanResetList => ListLengthChanged && !HasListHeading;
    internal bool IsNamedFile => Address != null && Field.IsNamedRecording;
    private bool IsSilence =>
        Field.IsTacticalCue && IsSlot && Field.Container?.Parent?.Name == "VoiceSet";
    internal bool IsUnassigned => FilePath == null && string.IsNullOrEmpty(Address) && !IsSilence;
    internal string FileName =>
        FilePath != null ? Path.GetFileName(FilePath)
        : !string.IsNullOrEmpty(Address) ? Path.GetFileName(Address)
        : IsSilence ? "Silence"
        : "No clip";

    /// <summary>
    /// Captures the displayed slot and its effective source without changing the owning field.
    /// </summary>
    /// <param name="field">The owning XML setting or audio directory.</param>
    /// <param name="index">The list index, or minus one for a single file or empty list.</param>
    /// <param name="group">The usage category.</param>
    /// <param name="heading">The filter and heading for this recording.</param>
    /// <param name="cue">The purpose of the clip.</param>
    /// <param name="address">The scoped address requested by the player.</param>
    /// <param name="filePath">The resolved file, if present.</param>
    /// <param name="source">The source label for this file.</param>
    /// <param name="local">Whether the project supplies the file.</param>
    /// <param name="listLengthChanged">Whether individual inherited slots cannot be paired by index.</param>
    /// <param name="overridesFile">Whether removing this file would reveal an inherited copy.</param>
    /// <param name="inheritedValue">The independently restorable assignment, if any.</param>
    /// <param name="owners">The assignments sharing this effective file.</param>
    /// <param name="requiredBy">Another assignment with no fallback for this recording.</param>
    /// <param name="localRevision">The observed local file revision for destructive edits.</param>
    internal ContentEditorAudioClip(
        ContentPackEditorField field,
        int index,
        ContentEditorAudioGroup group,
        string heading,
        string cue,
        string address,
        string filePath,
        string source,
        bool local,
        bool listLengthChanged,
        bool overridesFile,
        string inheritedValue,
        IReadOnlyList<string> owners,
        string requiredBy,
        string localRevision
    )
    {
        Field = field;
        Index = index;
        Category = group;
        CueHelp = group == ContentEditorAudioGroup.Weapons ? field.HelpText : null;
        Group = heading;
        ListName = HasListHeading ? Group : cue;
        // Numbered variants and playlist tracks sort by their numeric slot within the cue.
        CueName = IsTrack ? string.Empty : cue;
        Cue =
            IsSlot && !IsTrack && field.XmlElement.Elements().Skip(1).Any()
                ? cue + " " + (index + 1)
                : cue;
        Address = address;
        FilePath = filePath;
        Source = source;
        LocalFile = local;
        LocalRevision = localRevision;
        ListLengthChanged = listLengthChanged;
        OverridesFile = overridesFile;
        InheritedValue = inheritedValue;
        Owners = owners;
        RequiredBy = requiredBy;
        _searchText =
            NormalizeSearch(Cue)
            + "\n"
            + NormalizeSearch(Group)
            + "\n"
            + NormalizeSearch(FileName)
            + (
                group != ContentEditorAudioGroup.Weapons || owners.Count == 0
                    ? string.Empty
                    : "\n" + string.Join("\n", owners.Distinct().Select(NormalizeSearch))
            );
    }

    /// <summary>
    /// Treats spaces and file separators alike, including around numbered cues.
    /// </summary>
    /// <param name="value">A displayed value or the user's search text.</param>
    /// <returns>The text with word separators removed.</returns>
    internal static string NormalizeSearch(string value) =>
        Regex.Replace(value, @"[\s_-]+", string.Empty);

    /// <summary>
    /// Matches the cue, category or filename without crossing column boundaries.
    /// </summary>
    /// <param name="term">The normalized search term.</param>
    /// <returns>Whether the clip matches the search.</returns>
    internal bool Matches(string term) =>
        _searchText.Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Identifies an authored member or a file control rebuilt from the current project.
    /// </summary>
    /// <param name="field">The previously displayed assignment.</param>
    /// <returns>Whether revealing or previewing this row targets the same control.</returns>
    internal bool SameAssignment(ContentPackEditorField field) => Field.SameAssignment(field);

    /// <summary>
    /// Compares assignments across layout passes, including repeated and directory entries.
    /// </summary>
    /// <param name="other">The previous assignment.</param>
    /// <returns>Whether both clips represent the same field, slot and address.</returns>
    internal bool SameSlot(ContentEditorAudioClip other) =>
        other != null
        && SameAssignment(other.Field)
        && Index == other.Index
        && Address == other.Address;
}
