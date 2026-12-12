using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

/// <summary>
/// Edits a detached event using the installed content schema and preserves untouched authored blocks.
/// </summary>
internal sealed class ContentEditorEventDraft
{
    private readonly XElement original;

    internal XElement Root { get; }
    internal bool HasChanges => !XNode.DeepEquals(original, Root);

    /// <summary>
    /// Opens a draft without modifying the project document.
    /// </summary>
    /// <param name="eventElement">The selected authored event.</param>
    internal ContentEditorEventDraft(XElement eventElement)
    {
        original = eventElement;
        Root = new XElement(eventElement);
    }

    /// <summary>
    /// Opens the same event schema used to validate submitted definitions.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>The event schema set.</returns>
    internal static XmlSchemaSet ReadSchemas(string contentRoot)
    {
        string path = Path.Combine(contentRoot, "Application", "Schemas", "game-events.xsd");
        XmlSchemaSet schemas = new();
        using XmlReader reader = XmlReader.Create(path);
        schemas.Add(null, reader);
        return schemas;
    }

    /// <summary>
    /// Resolves the event declaration from the installed schema.
    /// </summary>
    /// <param name="contentRoot">The installed content directory.</param>
    /// <returns>The schema declaration for one event.</returns>
    internal static XmlSchemaElement ReadDefinition(string contentRoot)
    {
        XmlSchemaSet schemas = ReadSchemas(contentRoot);
        schemas.Compile();
        if (
            schemas.GlobalElements[new XmlQualifiedName("GameEvents")] is XmlSchemaElement catalog
            && FindChild(catalog, "GameEvent") is XmlSchemaElement definition
        )
            return definition;
        throw new InvalidDataException(
            "The installed content is missing the game event definition."
        );
    }

    /// <summary>
    /// Finds the schema declaration for a named child, including children inside choices.
    /// </summary>
    /// <param name="parent">The containing schema declaration.</param>
    /// <param name="name">The authored element name.</param>
    /// <returns>The matching child declaration, if present.</returns>
    internal static XmlSchemaElement FindChild(XmlSchemaElement parent, string name) =>
        GetElements(GetParticle(parent)).FirstOrDefault(child => child.Name == name);

    /// <summary>
    /// Reads the concrete attributes, including those inherited from base schema types.
    /// </summary>
    /// <param name="element">The schema declaration to inspect.</param>
    /// <returns>The attributes in a stable order.</returns>
    internal static IEnumerable<XmlSchemaAttribute> GetAttributes(XmlSchemaElement element) =>
        (element.ElementSchemaType as XmlSchemaComplexType)
            ?.AttributeUses.Values.Cast<XmlSchemaAttribute>()
            .OrderBy(attribute => attribute.Name, StringComparer.Ordinal)
        ?? Enumerable.Empty<XmlSchemaAttribute>();

    /// <summary>
    /// Finds the child elements that can be inserted into the current block.
    /// </summary>
    /// <param name="parent">The current authored container.</param>
    /// <param name="definition">The container's schema declaration.</param>
    /// <returns>The available element declarations.</returns>
    internal static IEnumerable<XmlSchemaElement> GetChoices(
        XElement parent,
        XmlSchemaElement definition
    ) =>
        GetAvailable(
            GetParticle(definition),
            parent?.Elements().Select(element => element.Name.LocalName).ToArray()
                ?? Array.Empty<string>()
        );

    /// <summary>
    /// Reads the values of a schema enumeration.
    /// </summary>
    /// <param name="type">The declared value type.</param>
    /// <returns>The authored values in schema order.</returns>
    internal static IEnumerable<string> GetValues(XmlSchemaType type) =>
        (type as XmlSchemaSimpleType)?.Content is XmlSchemaSimpleTypeRestriction restriction
            ? restriction.Facets.OfType<XmlSchemaEnumerationFacet>().Select(facet => facet.Value)
            : Enumerable.Empty<string>();

    /// <summary>
    /// Inserts a block in the order defined by its schema and leaves repeating choices in authored order.
    /// </summary>
    /// <param name="parent">The draft container.</param>
    /// <param name="definition">The container's schema declaration.</param>
    /// <param name="name">The requested child name.</param>
    /// <returns>The newly inserted draft element.</returns>
    internal static XElement AddChild(XElement parent, XmlSchemaElement definition, string name)
    {
        XElement child = new(name);
        if (parent.Name == "GameEvent")
        {
            XElement nextSetupBlock = name switch
            {
                "ForEach" => parent.Element("Bindings") ?? parent.Element("Schedule"),
                "Bindings" => parent.Element("Schedule"),
                _ => null,
            };
            if (nextSetupBlock != null)
            {
                nextSetupBlock.AddBeforeSelf(child);
                return child;
            }
        }
        if (GetParticle(definition) is XmlSchemaSequence sequence)
        {
            string[][] slots = sequence
                .Items.Cast<XmlSchemaParticle>()
                .Select(item => GetElements(item).Select(element => element.Name).ToArray())
                .ToArray();
            int slot = Array.FindIndex(slots, names => names.Contains(name));
            HashSet<string> later = slots.Skip(slot + 1).SelectMany(names => names).ToHashSet();
            XElement next = parent
                .Elements()
                .FirstOrDefault(element => later.Contains(element.Name.LocalName));
            if (next != null)
            {
                next.AddBeforeSelf(child);
                return child;
            }
        }
        parent.Add(child);
        return child;
    }

    /// <summary>
    /// Replaces the activation source and keeps event-level bindings in their authored position.
    /// </summary>
    /// <param name="name">The chosen schedule or trigger.</param>
    /// <param name="scheduled">Whether the choice is driven by campaign time.</param>
    /// <returns>The new schedule or trigger block.</returns>
    internal XElement SetActivation(string name, bool scheduled)
    {
        Root.Element("Schedule")?.Remove();
        Root.Element("Triggers")?.Remove();
        XElement choice = new(name);
        XElement container = new(scheduled ? "Schedule" : "Triggers", choice);
        XElement preceding = scheduled
            ? Root.Element("Bindings") ?? Root.Element("ForEach") ?? Root.Element("InstanceID")
            : Root.Element("InstanceID");
        if (preceding == null)
            Root.AddFirst(container);
        else
            preceding.AddAfterSelf(container);
        return choice;
    }

    /// <summary>
    /// Sets or clears an attribute on the detached draft.
    /// </summary>
    /// <param name="element">The block being edited.</param>
    /// <param name="name">The field's schema name.</param>
    /// <param name="value">The authored value, or an empty value to omit the field.</param>
    internal static void SetAttribute(XElement element, string name, string value) =>
        element.SetAttributeValue(name, value == string.Empty ? null : value);

    /// <summary>
    /// Updates scalar content without recreating its parent.
    /// </summary>
    /// <param name="element">The scalar draft element.</param>
    /// <param name="value">The authored text.</param>
    internal static void SetText(XElement element, string value) => element.Value = value;

    /// <summary>
    /// Adds or updates one scalar child while leaving absent empty fields untouched.
    /// </summary>
    /// <param name="parent">The containing draft block.</param>
    /// <param name="definition">The parent's schema declaration.</param>
    /// <param name="name">The scalar child's name.</param>
    /// <param name="value">The authored text.</param>
    internal static void SetChildText(
        XElement parent,
        XmlSchemaElement definition,
        string name,
        string value
    )
    {
        XElement element = parent.Element(name);
        if (element == null && value.Length == 0)
            return;
        SetText(element ?? AddChild(parent, definition, name), value);
    }

    /// <summary>
    /// Removes the selected draft block.
    /// </summary>
    /// <param name="element">The block to remove.</param>
    internal static void Remove(XElement element) => element.Remove();

    /// <summary>
    /// Reorders an action relative to its adjacent action.
    /// </summary>
    /// <param name="element">The action to move.</param>
    /// <param name="before">Whether it moves earlier in the list.</param>
    internal static void MoveAction(XElement element, bool before)
    {
        XElement neighbor = before
            ? element.ElementsBeforeSelf().LastOrDefault()
            : element.ElementsAfterSelf().FirstOrDefault();
        if (neighbor == null)
            return;
        element.Remove();
        if (before)
            neighbor.AddBeforeSelf(element);
        else
            neighbor.AddAfterSelf(element);
    }

    /// <summary>
    /// Checks inputs required by event actions but optional in the schema because they accept bindings.
    /// </summary>
    /// <returns>The first problem to fix, or null when the draft can be submitted.</returns>
    internal string GetInputError() =>
        Root.Descendants("SendMessage")
            .Any(message =>
                string.IsNullOrWhiteSpace((string)message.Attribute("RecipientFactionInstanceID"))
                && string.IsNullOrWhiteSpace((string)message.Attribute("RecipientFactionBinding"))
            )
            ? "Choose a recipient for each message."
            : null;

    /// <summary>
    /// Reads the child model of a complex element.
    /// </summary>
    /// <param name="definition">The element's declaration.</param>
    /// <returns>The compiled schema particle, if the element contains children.</returns>
    private static XmlSchemaParticle GetParticle(XmlSchemaElement definition) =>
        (definition?.ElementSchemaType as XmlSchemaComplexType)?.ContentTypeParticle;

    /// <summary>
    /// Enumerates child declarations without descending into the children's own content.
    /// </summary>
    /// <param name="particle">The containing schema particle.</param>
    /// <returns>The child declarations in schema order.</returns>
    private static IEnumerable<XmlSchemaElement> GetElements(XmlSchemaParticle particle) =>
        particle switch
        {
            XmlSchemaElement element => new[] { element },
            XmlSchemaGroupBase group => group
                .Items.Cast<XmlSchemaParticle>()
                .SelectMany(GetElements),
            _ => Enumerable.Empty<XmlSchemaElement>(),
        };

    /// <summary>
    /// Applies the schema's occurrence limits and exclusive choices to the authored child names.
    /// </summary>
    /// <param name="particle">The current schema particle.</param>
    /// <param name="existing">The existing child names in the container.</param>
    /// <returns>The declarations that can still be added.</returns>
    private static IEnumerable<XmlSchemaElement> GetAvailable(
        XmlSchemaParticle particle,
        IReadOnlyList<string> existing
    )
    {
        if (particle is XmlSchemaElement element)
            return existing.Count(name => name == element.Name) < element.MaxOccurs
                ? new[] { element }
                : Enumerable.Empty<XmlSchemaElement>();
        if (particle is XmlSchemaChoice choice)
        {
            if (choice.MaxOccurs > 1)
                return existing.Count < choice.MaxOccurs
                    ? GetElements(choice)
                    : Enumerable.Empty<XmlSchemaElement>();
            var branches = choice.Items.Cast<XmlSchemaParticle>().ToArray();
            XmlSchemaParticle chosen = branches.FirstOrDefault(branch =>
                GetElements(branch).Any(option => existing.Contains(option.Name))
            );
            return chosen == null
                ? branches.SelectMany(branch => GetAvailable(branch, existing))
                : GetAvailable(chosen, existing);
        }
        return particle is XmlSchemaGroupBase group
            ? group.Items.Cast<XmlSchemaParticle>().SelectMany(item => GetAvailable(item, existing))
            : Enumerable.Empty<XmlSchemaElement>();
    }
}
