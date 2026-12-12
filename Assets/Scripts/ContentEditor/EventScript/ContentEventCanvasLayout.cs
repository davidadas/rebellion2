using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Util.IO;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Saves an event's canvas positions and unconnected blocks in the editor profile.
/// </summary>
internal sealed class ContentEventCanvasLayout
{
    internal const string EventRootSlot = "GameEvent";

    private readonly string _path;
    private readonly HashSet<XElement> _acceptedStaging = new();
    private Snapshot _saved;
    private XElement _event;

    internal Dictionary<XElement, Vector2> Positions { get; } = new();
    internal Dictionary<XElement, string> Staged { get; } = new();
    internal bool HasUnappliedStaging => !_acceptedStaging.SetEquals(Staged.Keys);
    internal bool HasUnconnectedCards =>
        _event != null
            ? Staged.Count > 0
            : _saved.Cards.Any(card => !string.IsNullOrEmpty(card.Section));

    [Serializable]
    private sealed class Snapshot
    {
        public List<Placement> Cards = new();
    }

    [Serializable]
    private sealed class Placement
    {
        public string Name;
        public string Key;
        public string Address;
        public string Section;
        public string Xml;
        public Vector2 Position;
    }

    /// <summary>
    /// Loads the local canvas state for the version of the event owned by the project.
    /// </summary>
    /// <param name="projectRoot">The full path of the working project.</param>
    /// <param name="recordKey">The event's record key in that project.</param>
    /// <param name="accepted">The accepted event associated with this layout.</param>
    internal ContentEventCanvasLayout(string projectRoot, string recordKey, XElement accepted)
    {
        string legacy = LayoutPath(projectRoot, recordKey, null);
        _path = LayoutPath(projectRoot, recordKey, accepted);
        _saved = Load(File.Exists(_path) ? _path : legacy);
    }

    /// <summary>
    /// Checks whether the project still owns the revision associated with this layout.
    /// </summary>
    /// <param name="projectRoot">The working project path.</param>
    /// <param name="recordKey">The accepted event's record key.</param>
    /// <param name="accepted">The current accepted event.</param>
    /// <returns>Whether the same accepted revision is open.</returns>
    internal bool Matches(string projectRoot, string recordKey, XElement accepted) =>
        _path == LayoutPath(projectRoot, recordKey, accepted);

    /// <summary>
    /// Removes a detached card and its placement as one local edit.
    /// </summary>
    /// <param name="block">The detached card to remove.</param>
    internal void Unstage(XElement block)
    {
        Staged.Remove(block);
        Positions.Remove(block);
    }

    /// <summary>
    /// Restores previously placed cards when the XML draft is parsed into new elements.
    /// </summary>
    /// <param name="draft">The current parsed draft.</param>
    internal void Bind(EventScriptAuthoring draft)
    {
        if (draft == null || _event == draft.Event)
            return;
        Snapshot placements = _event == null ? _saved : Capture();
        if (_event == null)
        {
            foreach (
                Placement card in _saved.Cards.Where(card => !string.IsNullOrEmpty(card.Section))
            )
            {
                XElement block = RestoreStaged(draft, card);
                if (block == null)
                    continue;
                Staged.Add(block, card.Section);
                _acceptedStaging.Add(block);
                Positions.Add(block, card.Position);
            }
        }

        foreach (
            XElement block in Positions.Keys.Where(block => !Staged.ContainsKey(block)).ToArray()
        )
            Positions.Remove(block);
        _event = draft.Event;
        Placement[] attached = placements
            .Cards.Where(card => string.IsNullOrEmpty(card.Section))
            .ToArray();
        var byContent = attached.ToLookup(card => card.Key, StringComparer.Ordinal);
        var byAddress = attached.ToLookup(card => card.Address, StringComparer.Ordinal);
        var candidates = Keys(_event, attached.Select(card => card.Name).ToHashSet()).ToArray();
        HashSet<Placement> placed = new();
        foreach (var (block, key, _) in candidates)
        {
            Placement card = byContent[key].FirstOrDefault();
            if (card != null && placed.Add(card))
                Positions.Add(block, card.Position);
        }
        foreach (var (block, _, address) in candidates)
        {
            if (Positions.ContainsKey(block))
                continue;
            Placement card = byAddress[address].FirstOrDefault(card => !placed.Contains(card));
            if (card != null)
            {
                placed.Add(card);
                Positions.Add(block, card.Position);
            }
        }
    }

    /// <summary>
    /// Publishes the canvas state after a drop, drag, or edit of a positioned card.
    /// </summary>
    /// <returns>Whether the current layout was already saved or was written successfully.</returns>
    internal bool Save()
    {
        if (_event == null || Positions.Count == 0 && _saved.Cards.Count == 0)
            return true;

        Snapshot next = Capture();
        string json = JsonUtility.ToJson(next);
        try
        {
            if (json != JsonUtility.ToJson(_saved) || !File.Exists(_path))
                AtomicTextFile.WriteAllText(_path, json);
            _saved = next;
            _acceptedStaging.Clear();
            _acceptedStaging.UnionWith(Staged.Keys);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GameLogger.Warning("Event canvas layout could not be saved: " + exception.Message);
            return false;
        }
    }

    /// <summary>
    /// Saves the visual edit for the replacement XML before the project adopts it.
    /// </summary>
    /// <param name="projectRoot">The working project path.</param>
    /// <param name="recordKey">The key the accepted event will use, including any new ID.</param>
    /// <param name="accepted">The validated replacement event.</param>
    internal void StoreApplied(string projectRoot, string recordKey, EventScriptAuthoring accepted)
    {
        var target = new ContentEventCanvasLayout(projectRoot, recordKey, accepted.Event);
        Snapshot placements = _event == null ? _saved : Capture();
        if (target._saved.Cards.Count == 0 && placements.Cards.Count == 0)
            return;
        target._saved = placements;
        target.Bind(accepted);
        Snapshot applied = target.Capture();
        AtomicTextFile.WriteAllText(target._path, JsonUtility.ToJson(applied));
        if (target._path == _path)
        {
            _saved = applied;
            _acceptedStaging.Clear();
            _acceptedStaging.UnionWith(Staged.Keys);
        }
    }

    /// <summary>
    /// Serializes the current loose blocks and positioned attached cards.
    /// </summary>
    /// <returns>The complete local canvas state for the currently bound XML.</returns>
    private Snapshot Capture()
    {
        Snapshot next = new();
        foreach (var (block, section) in Staged)
            next.Cards.Add(
                new Placement
                {
                    Name = block.Name.LocalName,
                    Section = section,
                    Xml = block.ToString(SaveOptions.DisableFormatting),
                    Position = Positions[block],
                }
            );

        HashSet<string> names = Positions
            .Keys.Where(block => !Staged.ContainsKey(block))
            .Select(block => block.Name.LocalName)
            .ToHashSet();
        foreach (var (block, key, address) in Keys(_event, names))
        {
            if (Positions.TryGetValue(block, out Vector2 position))
                next.Cards.Add(
                    new Placement
                    {
                        Name = block.Name.LocalName,
                        Key = key,
                        Address = address,
                        Position = position,
                    }
                );
        }

        return next;
    }

    /// <summary>
    /// Finds a detached block's declaration through the schema path of its former parent.
    /// </summary>
    /// <param name="catalog">The event schema loaded for the project.</param>
    /// <param name="slotPath">The parent elements below the event root, or the root slot.</param>
    /// <param name="name">The detached block's element name.</param>
    /// <returns>The declaration used to check connections, or null if its slot is unavailable.</returns>
    internal static EventScriptField StagedField(
        EventScriptCatalog catalog,
        string slotPath,
        string name
    )
    {
        var type = catalog.EventType;
        if (slotPath != EventRootSlot)
            foreach (string section in slotPath.Split('/'))
                type = catalog.Child(type, section)?.Type;
        return catalog.Child(type, name);
    }

    /// <summary>
    /// Restores saved XML or creates the empty block stored by an older editor layout.
    /// </summary>
    /// <param name="draft">The authoring context used to restore older palette drops.</param>
    /// <param name="card">The saved unconnected placement.</param>
    /// <returns>The detached block, or null if the placement cannot be restored.</returns>
    private static XElement RestoreStaged(EventScriptAuthoring draft, Placement card)
    {
        if (string.IsNullOrEmpty(card.Xml))
        {
            EventScriptField field = StagedField(draft.Catalog, card.Section, card.Name);
            return field == null ? null : draft.CreateBlock(field);
        }

        try
        {
            XElement block = XElement.Parse(card.Xml, LoadOptions.PreserveWhitespace);
            return block.Name.LocalName == card.Name ? block : null;
        }
        catch (XmlException exception)
        {
            GameLogger.Warning("Unconnected event block could not be read: " + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Reads the last complete layout while allowing an event with no stored layout to open.
    /// </summary>
    /// <param name="path">The exact revision's layout or the legacy layout path.</param>
    /// <returns>The saved cards or an empty layout.</returns>
    private static Snapshot Load(string path)
    {
        try
        {
            if (
                File.Exists(path)
                && JsonUtility.FromJson<Snapshot>(AtomicTextFile.ReadAllText(path)) is { } saved
            )
            {
                saved.Cards ??= new List<Placement>();
                saved.Cards.RemoveAll(card =>
                    card == null
                    || string.IsNullOrEmpty(card.Name)
                    || !float.IsFinite(card.Position.x)
                    || !float.IsFinite(card.Position.y)
                );
                return saved;
            }
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GameLogger.Warning("Event canvas layout could not be read: " + exception.Message);
        }
        return new Snapshot();
    }

    /// <summary>
    /// Identifies cards by their content and by their address within the authored tree.
    /// </summary>
    /// <param name="document">The event tree containing the cards.</param>
    /// <param name="names">The element names that have any manually positioned cards.</param>
    /// <returns>The blocks and the keys available to reattach their placements.</returns>
    private static IEnumerable<(XElement Block, string Key, string Address)> Keys(
        XElement document,
        HashSet<string> names
    )
    {
        if (names.Count == 0)
            yield break;
        if (names.Contains(document.Name.LocalName))
            yield return (document, EventRootSlot, EventRootSlot);

        using SHA256 hash = SHA256.Create();
        Dictionary<string, int> copies = new();
        foreach (
            XElement block in document
                .Descendants()
                .Where(block => names.Contains(block.Name.LocalName))
        )
        {
            string digest = Digest(hash, block.ToString(SaveOptions.DisableFormatting));
            int occurrence = copies.GetValueOrDefault(digest);
            copies[digest] = occurrence + 1;
            string address = string.Join(
                "/",
                block
                    .AncestorsAndSelf()
                    .Reverse()
                    .Skip(1)
                    .Select(element =>
                        element.Name.LocalName
                        + ":"
                        + element
                            .ElementsBeforeSelf(element.Name)
                            .Count()
                            .ToString(CultureInfo.InvariantCulture)
                    )
            );
            yield return (
                block,
                digest + "-" + occurrence.ToString(CultureInfo.InvariantCulture),
                address
            );
        }
    }

    /// <summary>
    /// Names a profile snapshot for the content the project can restore through history.
    /// </summary>
    /// <param name="projectRoot">The working project path.</param>
    /// <param name="recordKey">The event's key in that project.</param>
    /// <param name="accepted">The accepted XML, or null to locate a legacy snapshot.</param>
    /// <returns>The independent profile path for this event revision.</returns>
    private static string LayoutPath(string projectRoot, string recordKey, XElement accepted)
    {
        using SHA256 hash = SHA256.Create();
        string project =
            Path.DirectorySeparatorChar == '\\' ? projectRoot.ToUpperInvariant() : projectRoot;
        string identity = project + "\0" + recordKey;
        if (accepted != null)
            identity += "\0" + accepted.ToString(SaveOptions.DisableFormatting);
        string key = Digest(hash, identity);
        return Path.Combine(UserDataPaths.Root, "event-canvas-layouts", key + ".json");
    }

    /// <summary>
    /// Produces an identifier that fits in a file name or a saved placement key.
    /// </summary>
    /// <param name="hash">The hashing algorithm reused within the layout operation.</param>
    /// <param name="value">The identity text.</param>
    /// <returns>The hexadecimal digest.</returns>
    private static string Digest(SHA256 hash, string value) =>
        BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
}
