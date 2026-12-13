using System.Collections.Generic;

/// <summary>
/// Describes a managed release or cached download that the player can review for removal.
/// </summary>
public sealed class ModCleanupItem
{
    public string Key { get; }
    public string Name { get; }
    public long Bytes { get; }
    public string RetentionReason { get; }

    /// <summary>
    /// Describes the storage available to a cleanup operation.
    /// </summary>
    /// <param name="key">The stable identity of the storage.</param>
    /// <param name="name">The installed release or download name.</param>
    /// <param name="bytes">The file bytes available to remove.</param>
    /// <param name="retentionReason">The reason a release is protected, when applicable.</param>
    internal ModCleanupItem(string key, string name, long bytes, string retentionReason = null)
    {
        Key = key;
        Name = name;
        Bytes = bytes;
        RetentionReason = retentionReason;
    }
}

/// <summary>
/// Identifies content that a save or remembered setup still needs.
/// </summary>
public sealed class ContentVersionUse
{
    public string ID { get; }
    public string Version { get; }
    public bool IsPack { get; }
    public string Reason { get; }

    /// <summary>
    /// Captures a reason to retain an installed content release.
    /// </summary>
    /// <param name="id">The native pack or mod ID.</param>
    /// <param name="version">The exact version, or null if the selection is unversioned.</param>
    /// <param name="isPack">Whether the reference is a game pack.</param>
    /// <param name="reason">The save or setup that uses the content.</param>
    public ContentVersionUse(string id, string version, bool isPack, string reason)
    {
        ID = id;
        Version = version;
        IsPack = isPack;
        Reason = reason;
    }
}

/// <summary>
/// Captures the exact release and download removals reviewed by the player.
/// </summary>
public sealed class ModCleanupPlan
{
    public IReadOnlyList<ModCleanupItem> Items { get; }
    public long Bytes { get; }
    internal string Revision { get; }

    /// <summary>
    /// Captures the removal preview and the ownership records it was calculated from.
    /// </summary>
    /// <param name="items">The selected releases and downloads.</param>
    /// <param name="bytes">The unique file bytes to remove.</param>
    /// <param name="revision">The current installation registry revision.</param>
    internal ModCleanupPlan(IReadOnlyList<ModCleanupItem> items, long bytes, string revision)
    {
        Items = items;
        Bytes = bytes;
        Revision = revision;
    }
}
