using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using System.Xml.Schema;

/// <summary>
/// Edits a detached event draft using the declarations for each XML position.
/// </summary>
internal sealed class EventScriptAuthoring
{
    internal EventScriptCatalog Catalog { get; }
    internal XElement Event { get; }

    /// <summary>
    /// Binds the detached draft to the active content schema.
    /// </summary>
    /// <param name="catalog">The declarations used to edit the draft.</param>
    /// <param name="element">The parsed event draft.</param>
    internal EventScriptAuthoring(EventScriptCatalog catalog, XElement element)
    {
        Catalog = catalog;
        Event = element;
    }

    /// <summary>
    /// Resolves a draft element's type through its parents to distinguish context-dependent blocks.
    /// </summary>
    /// <param name="node">The element in this draft.</param>
    /// <returns>The element's schema type, or null for an unrecognized element.</returns>
    internal XmlSchemaType TypeOf(XElement node) =>
        node == Event ? Catalog.EventType
        : node?.Parent == null ? null
        : Catalog.Child(TypeOf(node.Parent), node.Name.LocalName)?.Type;

    /// <summary>
    /// Reads the authored value without materializing schema or runtime defaults.
    /// </summary>
    /// <param name="node">The owning block.</param>
    /// <param name="field">Its scalar field.</param>
    /// <returns>The stored value, or null if omitted.</returns>
    internal static string ReadValue(XElement node, EventScriptField field) =>
        field.IsAttribute ? (string)node.Attribute(field.Name) : (string)node.Element(field.Name);

    /// <summary>
    /// Edits or clears one scalar without reserializing surrounding blocks.
    /// </summary>
    /// <param name="node">The owning block.</param>
    /// <param name="field">The field to edit.</param>
    /// <param name="value">The new value, or empty to clear it.</param>
    /// <returns>Whether this changed the draft.</returns>
    internal bool SetValue(XElement node, EventScriptField field, string value)
    {
        string current = ReadValue(node, field);
        if (string.Equals(current ?? string.Empty, value ?? string.Empty, StringComparison.Ordinal))
            return false;
        value = string.IsNullOrEmpty(value) ? null : value;
        if (field.IsAttribute)
        {
            node.SetAttributeValue(field.Name, value);
            return true;
        }

        XElement child = node.Element(field.Name);
        if (value == null)
            child?.Remove();
        else if (child != null)
            child.Value = value;
        else if (CanAdd(node, TypeOf(node), field))
            Insert(node, field, new XElement(field.Name, value));
        else
            return false;
        return true;
    }

    /// <summary>
    /// Checks cardinality and exclusive sibling choices before inserting a field.
    /// </summary>
    /// <param name="owner">The existing owning element, if any.</param>
    /// <param name="type">The owner's schema type.</param>
    /// <param name="field">The proposed element declaration.</param>
    /// <returns>Whether another instance of the field can be added.</returns>
    internal bool CanAdd(XElement owner, XmlSchemaType type, EventScriptField field)
    {
        if (field == null)
            return false;
        if (owner == null || field.Repeats)
            return true;
        if (owner.Element(field.Name) != null)
            return false;
        return field.Choice == null
            || !owner
                .Elements()
                .Any(element =>
                    Catalog.Child(type, element.Name.LocalName)?.Choice == field.Choice
                );
    }

    /// <summary>
    /// Appends a block in a direct or wrapped slot, creating its wrapper on the first insertion.
    /// </summary>
    /// <param name="owner">The block containing the target slot.</param>
    /// <param name="container">The slot wrapper, or null for direct children.</param>
    /// <param name="field">The child declaration selected by the author.</param>
    /// <returns>The inserted child, or null if the slot cannot accept it.</returns>
    internal XElement Add(XElement owner, EventScriptField container, EventScriptField field)
    {
        XmlSchemaType ownerType = TypeOf(owner);
        XElement parent = container == null ? owner : owner.Element(container.Name);
        XmlSchemaType parentType = container?.Type ?? ownerType;
        if (!CanAdd(parent, parentType, field))
            return null;
        if (parent == null)
        {
            if (!CanAdd(owner, ownerType, container))
                return null;
            parent = Insert(owner, container, new XElement(container.Name));
        }
        return Insert(parent, field, new XElement(field.Name));
    }

    /// <summary>
    /// Lists the authored activation and scope elements that changing activation would replace.
    /// </summary>
    /// <param name="container">The schedule or trigger collection being edited.</param>
    /// <param name="field">The chosen activation.</param>
    /// <returns>The authored elements that would be removed.</returns>
    internal IReadOnlyList<XElement> ReplacedByActivation(
        EventScriptField container,
        EventScriptField field
    )
    {
        bool schedule = container.Name == "Schedule";
        return Event
            .Elements()
            .Where(element =>
                schedule
                    ? element.Name == "Triggers"
                        || element.Name == "Schedule"
                        || element.Name == "ForEach" && !SupportsScope(field.Name)
                    : element.Name == "Schedule" || element.Name == "ForEach"
            )
            .ToArray();
    }

    /// <summary>
    /// Changes the activation selection or appends a trigger to the current trigger collection.
    /// </summary>
    /// <param name="container">The schedule or trigger collection being edited.</param>
    /// <param name="field">The chosen activation declaration.</param>
    /// <returns>The new activation block.</returns>
    internal XElement SetActivation(EventScriptField container, EventScriptField field)
    {
        foreach (XElement replaced in ReplacedByActivation(container, field))
            replaced.Remove();
        return Add(Event, container, field);
    }

    /// <summary>
    /// Checks the runtime's recurring modes for per-target schedules.
    /// </summary>
    /// <param name="scheduleName">The authored schedule mode.</param>
    /// <returns>Whether the mode admits a target scope.</returns>
    internal static bool SupportsScope(string scheduleName) =>
        scheduleName is "Every" or "RandomInterval";

    /// <summary>
    /// Removes a block and prunes an empty optional collection wrapper.
    /// </summary>
    /// <param name="node">The block to remove.</param>
    internal void Remove(XElement node)
    {
        XElement parent = node.Parent;
        if (parent == null)
            return;
        node.Remove();
        if (
            !parent.HasElements
            && !parent.HasAttributes
            && EventScriptNaming.IsSection(parent.Name.LocalName)
            && (
                Catalog.Child(TypeOf(parent.Parent), parent.Name.LocalName) is { IsRequired: false }
                || parent.Parent == Event && parent.Name.LocalName is ("Schedule" or "Triggers")
            )
        )
        {
            foreach (XNode annotation in parent.Nodes().ToArray())
            {
                annotation.Remove();
                parent.AddBeforeSelf(annotation);
            }
            parent.Remove();
        }
    }

    /// <summary>
    /// Finds an adjacent block in the same ordered schema slot.
    /// </summary>
    /// <param name="node">The block the author wants to move.</param>
    /// <param name="offset">The direction, negative for earlier and positive for later.</param>
    /// <returns>The adjacent block, or null at a slot boundary.</returns>
    internal XElement MoveTarget(XElement node, int offset)
    {
        XElement neighbor =
            offset < 0
                ? node.ElementsBeforeSelf().LastOrDefault()
                : node.ElementsAfterSelf().FirstOrDefault();
        if (neighbor == null)
            return null;
        XmlSchemaType parentType = TypeOf(node.Parent);
        EventScriptField field = Catalog.Child(parentType, node.Name.LocalName);
        return
            field is { Repeats: true }
            && Catalog.Child(parentType, neighbor.Name.LocalName) is { Repeats: true } other
            && other.Order == field.Order
            ? neighbor
            : null;
    }

    /// <summary>
    /// Moves a block within its authored sequence.
    /// </summary>
    /// <param name="node">The block to move.</param>
    /// <param name="offset">The direction, negative for earlier and positive for later.</param>
    /// <returns>Whether the position changed.</returns>
    internal bool Move(XElement node, int offset)
    {
        XElement neighbor = MoveTarget(node, offset);
        if (neighbor == null)
            return false;
        node.Remove();
        if (offset < 0)
            neighbor.AddBeforeSelf(node);
        else
            neighbor.AddAfterSelf(node);
        return true;
    }

    /// <summary>
    /// Inserts a child before the first later slot while preserving authored sibling order.
    /// </summary>
    /// <param name="parent">The owning XML element.</param>
    /// <param name="field">The child's declaration.</param>
    /// <param name="child">The element to attach.</param>
    /// <returns>The attached element.</returns>
    private XElement Insert(XElement parent, EventScriptField field, XElement child)
    {
        XmlSchemaType type = TypeOf(parent);
        int order = Order(parent, field);
        XElement next = parent
            .Elements()
            .FirstOrDefault(element =>
                Catalog.Child(type, element.Name.LocalName) is { } candidate
                && Order(parent, candidate) > order
            );
        if (next == null)
            parent.Add(child);
        else
            next.AddBeforeSelf(child);
        return child;
    }

    /// <summary>
    /// Places shared bindings after triggers or before a schedule according to the event schema.
    /// </summary>
    /// <param name="parent">The owning XML element.</param>
    /// <param name="field">The slot whose order is needed.</param>
    /// <returns>The child's position relative to sibling slots.</returns>
    private int Order(XElement parent, EventScriptField field)
    {
        if (parent != Event)
            return field.Order;
        return field.Name switch
        {
            "InstanceID" => 0,
            "ForEach" or "Triggers" => 1,
            "Bindings" => 2,
            "Schedule" => 3,
            "Conditionals" => 4,
            "Actions" => 5,
            _ => 6,
        };
    }
}
