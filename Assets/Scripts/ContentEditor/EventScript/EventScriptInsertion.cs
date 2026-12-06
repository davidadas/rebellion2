using System.Xml.Linq;

/// <summary>
/// Inserts palette blocks into the correct top-level section of an event so authors can assemble
/// an event by clicking building blocks instead of typing XML structure.
/// </summary>
internal static class EventScriptInsertion
{
    /// <summary>
    /// Returns the top-level container element name a block belongs in, or null when the block is
    /// only valid nested inside another block.
    /// </summary>
    /// <param name="kind">The palette block kind.</param>
    /// <returns>The container element name, or null.</returns>
    internal static string ContainerFor(EventScriptBlockKind kind)
    {
        switch (kind)
        {
            case EventScriptBlockKind.Trigger:
                return "Triggers";
            case EventScriptBlockKind.Schedule:
                return "Schedule";
            case EventScriptBlockKind.Conditional:
                return "Conditionals";
            case EventScriptBlockKind.Action:
                return "Actions";
            default:
                return null;
        }
    }

    /// <summary>
    /// Appends a block to its section within an event, creating the section when required.
    /// </summary>
    /// <param name="eventElement">The GameEvent element to extend.</param>
    /// <param name="block">The palette block to insert.</param>
    /// <returns>The inserted element, or null when the block has no top-level section.</returns>
    internal static XElement Insert(XElement eventElement, EventScriptBlock block)
    {
        if (eventElement == null || block == null)
            return null;

        string containerName = ContainerFor(block.Kind);
        if (containerName == null)
            return null;

        XElement container = eventElement.Element(containerName);
        if (container == null)
        {
            container = new XElement(containerName);
            eventElement.Add(container);
        }

        XElement inserted = new XElement(block.ElementName);
        container.Add(inserted);
        return inserted;
    }
}
