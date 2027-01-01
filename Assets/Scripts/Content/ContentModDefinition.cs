using System;
using System.Collections.Generic;
using Rebellion.Util.Serialization;

/// <summary>
/// Declares a content mod's identity and version.
/// </summary>
[PersistableObject]
public sealed class ContentModDefinition
{
    [PersistableMember(Name = nameof(ID))]
    private string _id;

    [PersistableMember(Name = nameof(Version))]
    private string _version;

    [PersistableMember(Name = nameof(DisplayName))]
    private string _displayName;

    [PersistableMember(Name = nameof(BasePackID))]
    private string _basePackId;

    [PersistableMember(Name = nameof(BasePackVersion))]
    private string _basePackVersion;

    [PersistableMember(Name = nameof(Requires))]
    private ContentModRequirement[] _requires;

    [PersistableMember(Name = nameof(LoadAfter))]
    [PersistableCollectionItem(Name = "ModID")]
    private string[] _loadAfter;

    [PersistableMember(Name = nameof(LoadBefore))]
    [PersistableCollectionItem(Name = "ModID")]
    private string[] _loadBefore;

    [PersistableMember(Name = nameof(IncompatibleWith))]
    [PersistableCollectionItem(Name = "ModID")]
    private string[] _incompatibleWith;

    [PersistableMember(Name = nameof(ExtendsPack))]
    private bool _extendsPack;

    [PersistableMember(Name = nameof(ClientOnly))]
    private bool _clientOnly;

    /// <summary>
    /// Gets the stable mod identifier.
    /// </summary>
    public string ID => _id;

    /// <summary>
    /// Gets the mod version.
    /// </summary>
    public string Version => _version;

    /// <summary>
    /// Gets the immediate Projects directory name for a working copy, or null for an installation.
    /// </summary>
    [PersistableIgnore]
    public string ProjectFolder { get; private set; }

    /// <summary>
    /// Gets the player-facing mod name.
    /// </summary>
    public string DisplayName => _displayName;

    /// <summary>
    /// Gets the identifier of the content pack this mod extends.
    /// </summary>
    public string BasePackID => _basePackId;

    /// <summary>
    /// Gets the exact content-pack version this mod extends.
    /// </summary>
    public string BasePackVersion => _basePackVersion;

    public IReadOnlyList<ContentModRequirement> Requires =>
        _requires ?? Array.Empty<ContentModRequirement>();

    public IReadOnlyList<string> LoadAfter => _loadAfter ?? Array.Empty<string>();

    public IReadOnlyList<string> LoadBefore => _loadBefore ?? Array.Empty<string>();

    public IReadOnlyList<string> IncompatibleWith => _incompatibleWith ?? Array.Empty<string>();

    public bool ExtendsPack => _extendsPack;

    /// <summary>
    /// Gets whether this mod supplies only local presentation and is excluded from shared gameplay.
    /// </summary>
    public bool ClientOnly => _clientOnly;

    /// <summary>
    /// Only presentation mods may omit both parts of the pack requirement.
    /// </summary>
    public bool SupportsAllPacks => ClientOnly && BasePackID == null && BasePackVersion == null;

    /// <summary>
    /// Checks the selected release without binding a universal mod to its preview pack.
    /// </summary>
    /// <param name="id">The selected game pack ID.</param>
    /// <param name="version">The selected game pack release.</param>
    /// <returns>Whether this mod supports the selected release.</returns>
    public bool SupportsPack(string id, string version) =>
        SupportsAllPacks || (BasePackID == id && BasePackVersion == version);

    /// <summary>
    /// Marks a runtime definition as a working copy without altering the authored version.
    /// </summary>
    /// <param name="folder">The directory name relative to Projects.</param>
    /// <returns>The definition used by the Library and content loader.</returns>
    internal ContentModDefinition AsDevelopment(string folder)
    {
        var copy = (ContentModDefinition)MemberwiseClone();
        copy._displayName += " (Project)";
        copy.ProjectFolder = folder;
        return copy;
    }

    /// <summary>
    /// Checks whether both selections load the same releases from the same folders in order.
    /// </summary>
    /// <param name="left">The first ordered selection.</param>
    /// <param name="right">The second ordered selection.</param>
    /// <returns>True when every entry matches at the same position.</returns>
    internal static bool SameSelection(
        IReadOnlyList<ContentModDefinition> left,
        IReadOnlyList<ContentModDefinition> right
    )
    {
        if (left.Count != right.Count)
            return false;
        for (int i = 0; i < left.Count; i++)
        {
            if (
                left[i].ID != right[i].ID
                || left[i].Version != right[i].Version
                || left[i].ProjectFolder != right[i].ProjectFolder
            )
                return false;
        }
        return true;
    }

    /// <summary>
    /// Captures working folders in load order. An empty array denotes an entirely installed stack.
    /// </summary>
    /// <param name="mods">The selected definitions in load order.</param>
    /// <returns>Relative folder names with empty entries for installed mods.</returns>
    public static string[] GetProjectFolders(IReadOnlyList<ContentModDefinition> mods)
    {
        string[] folders = null;
        for (int i = 0; i < mods.Count; i++)
        {
            if (mods[i].ProjectFolder == null)
                continue;
            if (folders == null)
            {
                folders = new string[mods.Count];
                Array.Fill(folders, string.Empty);
            }
            folders[i] = mods[i].ProjectFolder;
        }
        return folders ?? Array.Empty<string>();
    }

    /// <summary>
    /// Creates the manifest for a mod authored against an installed pack.
    /// </summary>
    /// <param name="id">The stable identifier for the new mod.</param>
    /// <param name="version">Its initial version.</param>
    /// <param name="displayName">Its name in the editor and game.</param>
    /// <param name="basePack">The required release, or null for all game packs.</param>
    /// <param name="clientOnly">Whether this mod only changes local presentation.</param>
    /// <returns>The new manifest.</returns>
    public static ContentModDefinition Create(
        string id,
        string version,
        string displayName,
        ContentPackDefinition basePack,
        bool clientOnly = false
    )
    {
        if (basePack == null && !clientOnly)
            throw new ArgumentNullException(nameof(basePack));
        return new ContentModDefinition
        {
            _id = id,
            _version = version,
            _displayName = displayName,
            _basePackId = basePack?.ID,
            _basePackVersion = basePack?.Version,
            _clientOnly = clientOnly,
            _extendsPack = !clientOnly,
        };
    }
}

/// <summary>
/// Declares an installed mod that must load first, optionally at an exact version.
/// </summary>
[PersistableObject(Name = "Mod")]
public sealed class ContentModRequirement
{
    [PersistableMember(Name = nameof(ID))]
    private string _id;

    [PersistableMember(Name = nameof(Version))]
    private string _version;

    public string ID => _id;

    public string Version => _version;

    /// <summary>
    /// Checks whether a mod release satisfies this requirement.
    /// </summary>
    /// <param name="mod">The candidate whose authored version is independent of release selection.</param>
    /// <returns>Whether the mod has the requested ID and any required version.</returns>
    internal bool MatchesRelease(ContentModDefinition mod) =>
        ID == mod.ID && (string.IsNullOrEmpty(Version) || Version == mod.Version);
}

/// <summary>
/// Describes a content mod that could not be discovered safely.
/// </summary>
public sealed class ContentModIssue
{
    /// <summary>
    /// Gets the best available stable identifier, falling back to the mod folder name.
    /// </summary>
    public string ID { get; }

    /// <summary>
    /// Gets the best available player-facing name, falling back to the mod folder name.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Gets the reason the mod could not be loaded.
    /// </summary>
    public string Message { get; }

    internal bool BlocksSelection { get; }

    internal bool IsDuplicate { get; }

    internal bool IsMissing { get; }

    internal string RequiredVersion { get; }

    /// <summary>
    /// Creates a failed content-mod discovery result.
    /// </summary>
    /// <param name="id">The best available mod identifier.</param>
    /// <param name="displayName">The best available player-facing name.</param>
    /// <param name="message">The discovery failure.</param>
    /// <param name="blocksSelection">Whether the requested selection must be corrected.</param>
    /// <param name="isDuplicate">Whether the ID refers to multiple installations.</param>
    /// <param name="isMissing">Whether a remembered release is unavailable.</param>
    /// <param name="requiredVersion">The unavailable remembered release, when specified.</param>
    public ContentModIssue(
        string id,
        string displayName,
        string message,
        bool blocksSelection = false,
        bool isDuplicate = false,
        bool isMissing = false,
        string requiredVersion = null
    )
    {
        ID = id ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        Message = message ?? string.Empty;
        BlocksSelection = blocksSelection;
        IsDuplicate = isDuplicate;
        IsMissing = isMissing;
        RequiredVersion = requiredVersion;
    }
}
