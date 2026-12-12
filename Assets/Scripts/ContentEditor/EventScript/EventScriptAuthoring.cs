using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

/// <summary>
/// A position in a block that accepts any of the listed declarations.
/// </summary>
internal sealed class EventScriptSlot
{
    internal EventScriptField Container { get; }
    internal IReadOnlyList<EventScriptField> Options { get; }
    internal string Name => Container?.Name ?? Options[0].Name;
    internal bool Repeats => Options[0].Repeats;
    internal bool IsChoice => !Repeats && Options.Count > 1;
    internal decimal Minimum => Options[0].MinimumInSlot;

    /// <summary>
    /// Describes the allowed entries for one direct or wrapped position.
    /// </summary>
    /// <param name="container">The optional XML wrapper.</param>
    /// <param name="options">The permitted declarations at this position.</param>
    internal EventScriptSlot(EventScriptField container, IReadOnlyList<EventScriptField> options)
    {
        Container = container;
        Options = options;
    }

    /// <summary>
    /// Finds the element that stores this slot's entries.
    /// </summary>
    /// <param name="owner">The block declaring the slot.</param>
    /// <returns>The owner or the existing wrapper, if present.</returns>
    internal XElement Parent(XElement owner) =>
        Container == null ? owner : owner.Element(Container.Name);

    /// <summary>
    /// Tests whether a declaration has an authored entry in this slot.
    /// </summary>
    /// <param name="parent">The element storing the entries, if present.</param>
    /// <param name="field">The declaration being checked.</param>
    /// <returns>Whether an element or attribute is present.</returns>
    internal static bool HasEntry(XElement parent, EventScriptField field) =>
        field.IsAttribute
            ? parent?.Attribute(field.Name) != null
            : parent?.Element(field.Name) != null;
}

/// <summary>
/// One schema slot or sequence position offered when wiring a card.
/// </summary>
internal readonly struct EventScriptConnection
{
    internal XElement Owner { get; }
    internal EventScriptField Container { get; }
    internal EventScriptField Field { get; }
    internal XElement After { get; }

    /// <summary>
    /// Identifies the placement of an unconnected block relative to its target.
    /// </summary>
    /// <param name="owner">The owning element or an existing sequence wrapper.</param>
    /// <param name="container">The child collection declaration when the owner wraps the slot.</param>
    /// <param name="field">The receiving declaration of the block.</param>
    /// <param name="after">A predecessor within the receiving collection.</param>
    internal EventScriptConnection(
        XElement owner,
        EventScriptField container,
        EventScriptField field,
        XElement after = null
    )
    {
        Owner = owner;
        Container = container;
        Field = field;
        After = after;
    }
}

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
    /// Identifies blocks whose descendants are edited in the owning card's inspector.
    /// </summary>
    /// <param name="node">The authored block.</param>
    /// <returns>Whether the block owns inline details.</returns>
    internal static bool UsesInlineInspector(XElement node) =>
        node?.Name.LocalName == "SendMessage";

    /// <summary>
    /// Resolves the card responsible for presenting an inline entry.
    /// </summary>
    /// <param name="node">The owner or one of its authored entries.</param>
    /// <returns>The enclosing inline editor's card element.</returns>
    internal static XElement InlineOwner(XElement node) =>
        node?.AncestorsAndSelf().FirstOrDefault(UsesInlineInspector);

    /// <summary>
    /// Enumerates the block slots that can be filled from the canvas palette.
    /// </summary>
    /// <param name="owner">The selected block or event root.</param>
    /// <returns>The available positions in authoring order.</returns>
    internal IEnumerable<EventScriptSlot> Slots(XElement owner)
    {
        if (owner == Event)
            return EventSlots();
        XmlSchemaType type = TypeOf(owner);
        IReadOnlyList<EventScriptField> fields = Catalog.Fields(type);
        List<EventScriptSlot> slots = new();
        string[] sourceNames = RuntimeChoice(type?.Name);
        if (sourceNames.Length > 0)
        {
            EventScriptField[] sources = sourceNames
                .Select(name =>
                    fields
                        .Where(field => field.Name == name)
                        .OrderByDescending(field => EventScriptSlot.HasEntry(owner, field))
                        .FirstOrDefault()
                )
                .Where(field => field != null)
                .ToArray();
            if (sources.Length > 1)
                slots.Add(new EventScriptSlot(null, sources));
        }
        foreach (
            IGrouping<int, EventScriptField> group in fields
                .Where(field => !field.IsAttribute && !sourceNames.Contains(field.Name))
                .GroupBy(field => field.Order)
        )
        {
            EventScriptField[] options = group.ToArray();
            EventScriptField first = options[0];
            if (options.Length == 1 && Catalog.IsSlotWrapper(first))
                slots.Add(new EventScriptSlot(first, Catalog.Fields(first.Type)));
            else if (options.Length > 1 || first.Repeats || !first.IsScalar)
                slots.Add(new EventScriptSlot(null, options));
        }
        return slots;
    }

    /// <summary>
    /// Lists activation and execution stages in their authoring order.
    /// </summary>
    /// <returns>The positions available at the root of the current event.</returns>
    private IEnumerable<EventScriptSlot> EventSlots()
    {
        foreach (
            string name in new[]
            {
                "Schedule",
                "Triggers",
                "ForEach",
                "Bindings",
                "Conditionals",
                "Actions",
            }
        )
        {
            EventScriptField field = Catalog.Child(Catalog.EventType, name);
            if (field == null)
                continue;
            if (name == "ForEach")
                yield return new EventScriptSlot(null, new[] { field });
            else
                yield return new EventScriptSlot(field, Catalog.Fields(field.Type));
        }
    }

    /// <summary>
    /// Finds the authored entry represented by an exclusive placement option.
    /// </summary>
    /// <param name="owner">The owning block.</param>
    /// <param name="slot">The position receiving an entry.</param>
    /// <param name="field">The option the author selected.</param>
    /// <returns>The entries that will be replaced.</returns>
    internal IReadOnlyList<XObject> ReplacedByChoice(
        XElement owner,
        EventScriptSlot slot,
        EventScriptField field
    )
    {
        if (owner == Event && slot.Name is "Schedule" or "Triggers")
            return ReplacedByActivation(slot.Container, field);
        XElement parent = slot.Parent(owner);
        if (!slot.IsChoice || parent == null)
            return Array.Empty<XObject>();
        return slot
            .Options.Where(option => option.Name != field.Name)
            .SelectMany(option =>
                new XObject[] { parent.Attribute(option.Name), parent.Element(option.Name) }
            )
            .Where(entry => entry != null)
            .ToArray();
    }

    /// <summary>
    /// Adds a slot entry or changes its exclusive choice through a single draft edit.
    /// </summary>
    /// <param name="owner">The owning block.</param>
    /// <param name="slot">The schema position receiving the entry.</param>
    /// <param name="field">The declaration chosen for that position.</param>
    /// <returns>The added entry or its owner when the choice is edited as a field.</returns>
    internal XElement Choose(XElement owner, EventScriptSlot slot, EventScriptField field)
    {
        if (
            !slot.Options.Contains(field)
            || owner.AncestorsAndSelf().Last() != Event
            || !CanOpenSlot(owner, slot)
        )
            return null;
        if (owner == Event && slot.Name is "Schedule" or "Triggers")
            return SetActivation(slot.Container, field);
        foreach (XObject replaced in ReplacedByChoice(owner, slot, field))
        {
            if (replaced is XAttribute attribute)
                attribute.Remove();
            else if (replaced is XElement element)
                element.Remove();
        }
        if (field.IsAttribute)
        {
            owner.SetAttributeValue(field.Name, string.Empty);
            return owner;
        }
        XElement child = Add(owner, slot.Container, field);
        return field.IsScalar && !field.Repeats && child != null ? child.Parent : child;
    }

    /// <summary>
    /// Identifies runtime source alternatives that the schema declares as independent fields.
    /// </summary>
    /// <param name="type">The authored block's schema type.</param>
    /// <returns>The alternative member names, in presentation order.</returns>
    private static string[] RuntimeChoice(string type) =>
        type switch
        {
            "RollChanceActionType" => new[] { "Probability", "ProbabilityBinding", "RollDouble" },
            "DamagePlanetResourcesActionType" => new[]
            {
                "LossProbabilityPerResource",
                "ProbabilityBinding",
                "RollDouble",
            },
            "EvaluateBindingConditionalType" => new[] { "CompareTo", "CompareToBinding" },
            "EventVariableConditionalType" => new[] { "CompareTo", "CompareToVariable" },
            "BackgroundImageType" => new[] { "Path", "Key", "Binding" },
            "MessageAudioType" => new[] { "Path", "Binding" },
            "OfficerVoiceType" => new[] { "Path", "Preset" },
            _ => Array.Empty<string>(),
        };

    /// <summary>
    /// Lists scalar controls and preserves the storage form used by the draft.
    /// </summary>
    /// <param name="node">The inspected block.</param>
    /// <returns>The fields to show for its current source selections.</returns>
    internal IEnumerable<EventScriptField> ScalarFields(XElement node)
    {
        string[] exclusive = Slots(node)
            .Where(slot => slot.Container == null && slot.IsChoice)
            .SelectMany(slot => slot.Options.Select(field => field.Name))
            .ToArray();
        return Catalog
            .Fields(TypeOf(node))
            .Where(field => field.IsScalar && !field.Repeats)
            .GroupBy(field => field.Name)
            .Select(group =>
                group.OrderByDescending(field => EventScriptSlot.HasEntry(node, field)).First()
            )
            .Where(field =>
                !exclusive.Contains(field.Name) || EventScriptSlot.HasEntry(node, field)
            );
    }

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
    /// <param name="value">The new value, or empty to clear an optional or non-text field.</param>
    /// <returns>Whether this changed the draft.</returns>
    internal bool SetValue(XElement node, EventScriptField field, string value)
    {
        string current = ReadValue(node, field);
        if (
            string.IsNullOrEmpty(value)
            && !(
                field.IsRequired
                && field.Type.QualifiedName == new XmlQualifiedName("string", XmlSchema.Namespace)
            )
        )
            value = null;
        if (string.Equals(current, value, StringComparison.Ordinal))
            return false;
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
    /// <param name="moving">The existing block that will vacate its slot, if any.</param>
    /// <returns>Whether another instance of the field can be added.</returns>
    internal bool CanAdd(
        XElement owner,
        XmlSchemaType type,
        EventScriptField field,
        XElement moving = null
    )
    {
        if (field is not { IsAttribute: false } || !Catalog.Fields(type).Contains(field))
            return false;
        if (owner == null || field.Repeats)
            return true;
        if (owner.Elements(field.Name).Any(element => element != moving))
            return false;
        return field.Choice == null
            || !owner
                .Elements()
                .Any(element =>
                    element != moving
                    && Catalog.Child(type, element.Name.LocalName)?.Choice == field.Choice
                );
    }

    /// <summary>
    /// Appends a block in a direct or wrapped slot, creating its wrapper on the first insertion.
    /// </summary>
    /// <param name="owner">The block containing the target slot.</param>
    /// <param name="container">The slot wrapper, or null for direct children.</param>
    /// <param name="field">The child declaration selected by the author.</param>
    /// <returns>The inserted child, or null if the slot cannot accept it.</returns>
    internal XElement Add(XElement owner, EventScriptField container, EventScriptField field) =>
        owner == null || field == null
            ? null
            : Attach(new EventScriptConnection(owner, container, field), CreateBlock(field));

    /// <summary>
    /// Finds compatible child slots and ordered positions for a card connected to a target.
    /// </summary>
    /// <param name="target">The existing block chosen on the canvas.</param>
    /// <param name="source">The block's declaration.</param>
    /// <param name="moving">The existing block being moved, or null for a detached block.</param>
    /// <returns>The schema positions that can receive the block.</returns>
    internal IEnumerable<EventScriptConnection> Connections(
        XElement target,
        EventScriptField source,
        XElement moving = null
    )
    {
        if (
            source == null
            || target?.AncestorsAndSelf().Last() != Event
            || moving != null && target.AncestorsAndSelf().Contains(moving)
        )
            yield break;

        XElement lastBinding = Event
            .Element("Bindings")
            ?.Elements()
            .LastOrDefault(node => node != moving);
        if (source == Catalog.Child(Catalog.EventType, "Conditionals"))
        {
            if (
                target == (lastBinding ?? Event)
                && CanAdd(Event, Catalog.EventType, source, moving)
            )
                yield return new EventScriptConnection(Event, null, source);
            yield break;
        }

        foreach (EventScriptConnection connection in ChildConnections(target, source, moving))
            yield return connection;

        XElement parent = target.Parent;
        XmlSchemaType parentType = TypeOf(parent);
        EventScriptField sibling = Catalog.Child(parentType, target.Name.LocalName);
        EventScriptField field = Catalog.Child(parentType, source.Name);
        if (
            sibling is { Repeats: true }
            && field is { Repeats: true }
            && field.Type == source.Type
            && field.Order == sibling.Order
        )
            yield return new EventScriptConnection(parent, null, field, target);

        XElement gate = Event.Element("Conditionals");
        if (target == gate || target == lastBinding)
        {
            foreach (EventScriptConnection connection in ChildConnections(Event, source, moving))
            {
                string section = connection.Container?.Name;
                if (
                    (target == lastBinding && section == "Conditionals")
                    || ((target == gate || gate == null) && section == "Actions")
                )
                    yield return connection;
            }
        }
    }

    /// <summary>
    /// Finds the original kind of slot for a parked entry now edited inside its owner's inspector.
    /// </summary>
    /// <param name="target">The card receiving the wire.</param>
    /// <param name="source">The saved declaration of the detached entry.</param>
    /// <param name="slotPath">The entry's saved parent schema path.</param>
    /// <returns>Compatible placements under the visible card.</returns>
    internal IEnumerable<EventScriptConnection> InlineConnections(
        XElement target,
        EventScriptField source,
        string slotPath
    )
    {
        if (source == null || slotPath == null || !UsesInlineInspector(target))
            yield break;
        string[] path = slotPath.Split('/');
        int inlineOwner = Array.IndexOf(path, target.Name.LocalName);
        if (inlineOwner < 0 || inlineOwner == path.Length - 1)
            yield break;

        foreach (XElement owner in target.Descendants())
        {
            if (
                Catalog.Child(TypeOf(owner.Parent), owner.Name.LocalName) is { } detail
                && Catalog.IsSlotWrapper(detail)
            )
                continue;
            foreach (EventScriptConnection connection in ChildConnections(owner, source, null))
            {
                IEnumerable<string> receiving = owner
                    .AncestorsAndSelf()
                    .TakeWhile(node => node != target)
                    .Reverse()
                    .Select(node => node.Name.LocalName);
                if (connection.Container != null)
                    receiving = receiving.Append(connection.Container.Name);
                if (receiving.SequenceEqual(path.Skip(inlineOwner + 1)))
                    yield return connection;
            }
        }
    }

    /// <summary>
    /// Finds slots the target itself owns that can accept the block.
    /// </summary>
    /// <param name="owner">The target block or activation.</param>
    /// <param name="source">The declaration of the block being wired.</param>
    /// <param name="moving">The existing block being moved, if any.</param>
    /// <returns>The compatible and available child slots.</returns>
    private IEnumerable<EventScriptConnection> ChildConnections(
        XElement owner,
        EventScriptField source,
        XElement moving
    )
    {
        foreach (EventScriptSlot slot in Slots(owner))
        {
            EventScriptField field = slot.Options.FirstOrDefault(option =>
                option.Name == source.Name && option.Type == source.Type && !option.IsAttribute
            );
            XElement parent = slot.Parent(owner);
            XmlSchemaType type = TypeOf(owner);
            if (
                field != null
                && CanOpenSlot(owner, slot)
                && CanAdd(parent, slot.Container?.Type ?? type, field, moving)
                && (parent != null || CanAdd(owner, type, slot.Container, moving))
            )
                yield return new EventScriptConnection(owner, slot.Container, field);
        }
    }

    /// <summary>
    /// Moves or connects a block at the selected position in the event.
    /// </summary>
    /// <param name="connection">The chosen compatible connection.</param>
    /// <param name="block">The block to attach or move.</param>
    /// <returns>The attached block, or null if that position is no longer available.</returns>
    internal XElement Connect(EventScriptConnection connection, XElement block) =>
        Attach(connection, block, firstInSlot: true);

    /// <summary>
    /// Places a block in a direct or wrapped schema slot.
    /// </summary>
    /// <param name="connection">The declaration and position receiving the block.</param>
    /// <param name="block">The block being inserted or moved.</param>
    /// <param name="firstInSlot">Whether an insertion without a predecessor leads the slot.</param>
    /// <returns>The attached block, or null if insertion is unavailable.</returns>
    private XElement Attach(
        EventScriptConnection connection,
        XElement block,
        bool firstInSlot = false
    )
    {
        XElement owner = connection.Owner;
        EventScriptField container = connection.Container;
        EventScriptField field = connection.Field;
        XElement after = connection.After;
        XElement originalParent = block.Parent;
        XmlSchemaType ownerType = TypeOf(owner);
        XElement parent = container == null ? owner : owner.Element(container.Name);
        XmlSchemaType parentType = container?.Type ?? ownerType;
        if (
            block.Name != field.Name
            || owner.AncestorsAndSelf().Last() != Event
            || originalParent != null
                && (
                    block.Ancestors().Last() != Event
                    || owner.AncestorsAndSelf().Contains(block)
                    || TypeOf(block) != field.Type
                )
            || after != null && (parent == null || after.Parent != parent || after == block)
            || !CanAdd(parent, parentType, field, block)
            || parent == null && !CanAdd(owner, ownerType, container, block)
        )
            return null;
        if (originalParent != null)
        {
            if (originalParent == parent || originalParent == owner)
                block.Remove();
            else
                Remove(block);
        }
        if (parent == null)
        {
            parent = Insert(owner, container, new XElement(container.Name));
        }
        if (after == null)
            return Insert(parent, field, block, firstInSlot);
        after.AddAfterSelf(block);
        return block;
    }

    /// <summary>
    /// Creates a block and opens its required collection positions without assigning values.
    /// </summary>
    /// <param name="field">The declaration for the new element.</param>
    /// <returns>The detached block with its required wrappers.</returns>
    internal XElement CreateBlock(EventScriptField field) =>
        new(
            field.Name,
            Catalog
                .Fields(field.Type)
                .Where(child => child.IsRequired && Catalog.IsSlotWrapper(child))
                .Select(child => new XElement(child.Name))
        );

    /// <summary>
    /// Lists the authored activation and scope elements that changing activation would replace.
    /// </summary>
    /// <param name="container">The schedule or trigger collection being edited.</param>
    /// <param name="field">The chosen schedule or trigger, or null to open a trigger list.</param>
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
    /// <param name="field">The chosen schedule or trigger, or null to open a trigger list.</param>
    /// <returns>The new activation block or trigger collection.</returns>
    internal XElement SetActivation(EventScriptField container, EventScriptField field)
    {
        if (field == null && container.Name != "Triggers")
            return null;
        foreach (XElement replaced in ReplacedByActivation(container, field))
            replaced.Remove();
        return field == null
            ? Event.Element(container.Name) ?? Add(Event, null, container)
            : Add(Event, container, field);
    }

    /// <summary>
    /// Checks the runtime's recurring modes for per-target schedules.
    /// </summary>
    /// <param name="scheduleName">The authored schedule mode.</param>
    /// <returns>Whether the mode admits a target scope.</returns>
    internal static bool SupportsScope(string scheduleName) =>
        scheduleName is "Every" or "RandomInterval";

    /// <summary>
    /// Checks whether a slot is available for the current activation.
    /// </summary>
    /// <param name="owner">The block containing the slot.</param>
    /// <param name="slot">The position that will receive an entry.</param>
    /// <returns>Whether the slot can be configured.</returns>
    internal bool CanOpenSlot(XElement owner, EventScriptSlot slot) =>
        owner != Event
        || slot.Name != "ForEach"
        || Event.Element("ForEach") != null
        || (
            Event.Element("Triggers") == null
            && Event.Element("Schedule")?.Elements().Any(mode => SupportsScope(mode.Name.LocalName))
                == true
        );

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
        if (!parent.HasElements && PrunesEmptySlot(parent))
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
    /// Checks whether removing the last block will also remove its collection wrapper.
    /// </summary>
    /// <param name="slot">The collection whose blocks may be removed.</param>
    /// <returns>Whether the collection can be pruned once empty.</returns>
    internal bool PrunesEmptySlot(XElement slot) =>
        !slot.HasAttributes
        && Catalog.Child(TypeOf(slot.Parent), slot.Name.LocalName) is { } wrapper
        && Catalog.IsSlotWrapper(wrapper)
        && (
            !wrapper.IsRequired
            || slot.Parent == Event && slot.Name.LocalName is ("Schedule" or "Triggers")
        );

    /// <summary>
    /// Lists the contiguous siblings that can be reordered within the same schema slot.
    /// </summary>
    /// <param name="node">The block the author wants to move.</param>
    /// <returns>The allowed sequence in its current order.</returns>
    internal List<XElement> OrderedSiblings(XElement node)
    {
        List<XElement> siblings = new();
        if (node.Parent == null)
            return siblings;
        XmlSchemaType parentType = TypeOf(node.Parent);
        EventScriptField field = Catalog.Child(parentType, node.Name.LocalName);
        if (field is not { Repeats: true })
            return siblings;

        Func<XElement, bool> sameSlot = sibling =>
            Catalog.Child(parentType, sibling.Name.LocalName) is { Repeats: true } other
            && other.Order == field.Order;
        siblings.AddRange(node.ElementsBeforeSelf().Reverse().TakeWhile(sameSlot).Reverse());
        siblings.Add(node);
        siblings.AddRange(node.ElementsAfterSelf().TakeWhile(sameSlot));
        return siblings;
    }

    /// <summary>
    /// Moves a block within its authored sequence.
    /// </summary>
    /// <param name="node">The block to move.</param>
    /// <param name="offset">The number of positions to move, negative for earlier.</param>
    /// <returns>Whether the position changed.</returns>
    internal bool Move(XElement node, int offset)
    {
        List<XElement> siblings = OrderedSiblings(node);
        int origin = siblings.IndexOf(node);
        int destination = origin + offset;
        if (origin < 0 || offset == 0 || destination < 0 || destination >= siblings.Count)
            return false;
        XElement neighbor = siblings[destination];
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
    /// <param name="firstInSlot">Whether to place it before other entries in the same slot.</param>
    /// <returns>The attached element.</returns>
    private XElement Insert(
        XElement parent,
        EventScriptField field,
        XElement child,
        bool firstInSlot = false
    )
    {
        XmlSchemaType type = TypeOf(parent);
        int order = Order(parent, field);
        XElement next = parent
            .Elements()
            .FirstOrDefault(element =>
                Catalog.Child(type, element.Name.LocalName) is { } candidate
                && Order(parent, candidate) >= (firstInSlot ? order : order + 1)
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
