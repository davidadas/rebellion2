using System;
using System.Collections.Generic;
using Rebellion.Game.Messages;

/// <summary>
/// Defines the single ordered catalog used to validate, project, and route Messages tabs.
/// </summary>
internal static class MessagesTabCatalog
{
    private static readonly MessagesTab[] _orderedTabs =
    {
        MessagesTab.All,
        MessagesTab.Support,
        MessagesTab.Fleet,
        MessagesTab.Mission,
        MessagesTab.Resource,
        MessagesTab.Manufacturing,
        MessagesTab.Defense,
        MessagesTab.Conflict,
        MessagesTab.Story,
        MessagesTab.Advice,
    };
    private static readonly IReadOnlyList<MessagesTab> _readOnlyOrderedTabs = Array.AsReadOnly(
        _orderedTabs
    );

    internal static int Count => _orderedTabs.Length;

    internal static IReadOnlyList<MessagesTab> OrderedTabs => _readOnlyOrderedTabs;

    /// <summary>
    /// Clamps an external numeric tab value to the authored tab range.
    /// </summary>
    /// <param name="tab">The external zero-based tab value.</param>
    /// <returns>The corresponding authored Messages tab.</returns>
    internal static MessagesTab Clamp(int tab)
    {
        return _orderedTabs[Math.Max(0, Math.Min(tab, _orderedTabs.Length - 1))];
    }

    /// <summary>
    /// Gets the semantic tab assigned to an authored slot.
    /// </summary>
    /// <param name="index">The zero-based authored slot.</param>
    /// <returns>The semantic Messages tab.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the slot is outside the catalog.</exception>
    internal static MessagesTab GetAt(int index)
    {
        if (index < 0 || index >= _orderedTabs.Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        return _orderedTabs[index];
    }

    /// <summary>
    /// Gets the message category represented by a semantic tab.
    /// </summary>
    /// <param name="tab">The semantic Messages tab.</param>
    /// <returns>The represented category, or null for the aggregate tab.</returns>
    internal static MessageType? GetMessageType(MessagesTab tab)
    {
        return tab switch
        {
            MessagesTab.Support => MessageType.PopularSupport,
            MessagesTab.Fleet => MessageType.Fleet,
            MessagesTab.Mission => MessageType.Mission,
            MessagesTab.Resource => MessageType.Resource,
            MessagesTab.Manufacturing => MessageType.Manufacturing,
            MessagesTab.Defense => MessageType.Defense,
            MessagesTab.Conflict => MessageType.Conflict,
            MessagesTab.Story => MessageType.Story,
            MessagesTab.Advice => MessageType.Advice,
            _ => null,
        };
    }

    /// <summary>
    /// Gets the displayed title assigned to a semantic tab.
    /// </summary>
    /// <param name="tab">The semantic Messages tab.</param>
    /// <returns>The displayed tab title.</returns>
    internal static string GetTitle(MessagesTab tab)
    {
        return tab switch
        {
            MessagesTab.All => GameText.Label("All Messages"),
            MessagesTab.Support => GameText.Label("Popular Support Messages"),
            MessagesTab.Fleet => GameText.Label("Fleet Messages"),
            MessagesTab.Mission => GameText.Label("Mission Messages"),
            MessagesTab.Resource => GameText.Label("Resource Messages"),
            MessagesTab.Manufacturing => GameText.Label("Manufacturing Messages"),
            MessagesTab.Defense => GameText.Label("Defense Messages"),
            MessagesTab.Conflict => GameText.Label("Conflict Messages"),
            MessagesTab.Story => GameText.Label("Story messages"),
            MessagesTab.Advice => GameText.Label("Advice Messages"),
            _ => string.Empty,
        };
    }
}
