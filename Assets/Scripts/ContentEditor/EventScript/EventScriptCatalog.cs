using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Schema;
using Rebellion.Game.Scripting;
using Rebellion.Util.Serialization;

/// <summary>
/// Exposes the same event schema used when the project accepts a draft.
/// </summary>
internal sealed class EventScriptCatalog
{
    private readonly Dictionary<XmlSchemaType, IReadOnlyList<EventScriptField>> fields = new();

    internal XmlSchemaType EventType { get; }

    /// <summary>
    /// Finds the event declaration in the compiled schema.
    /// </summary>
    /// <param name="schemas">The content installation's compiled event schema.</param>
    internal EventScriptCatalog(XmlSchemaSet schemas)
    {
        XmlSchemaElement document = (XmlSchemaElement)
            schemas.GlobalElements[new XmlQualifiedName("GameEvents")];
        EventType =
            Child(document?.ElementSchemaType, "GameEvent")?.Type
            ?? throw new InvalidDataException("The event schema has no GameEvent definition.");
    }

    /// <summary>
    /// Loads and compiles the schema for the current content installation.
    /// </summary>
    /// <param name="contentRoot">The installation containing the application schema.</param>
    /// <returns>The event schema used for editing and validation.</returns>
    internal static XmlSchemaSet LoadSchemas(string contentRoot)
    {
        XmlSchemaSet schemas = new();
        string path = Path.Combine(contentRoot, "Application", "Schemas", "game-events.xsd");
        using XmlReader reader = XmlReader.Create(path);
        schemas.Add(null, reader);
        schemas.Compile();
        return schemas;
    }

    /// <summary>
    /// Gets the authorable attributes and children in schema order for one type.
    /// </summary>
    /// <param name="type">The declaration at the current position in the event.</param>
    /// <returns>The fields declared at that position.</returns>
    internal IReadOnlyList<EventScriptField> Fields(XmlSchemaType type)
    {
        if (type is not XmlSchemaComplexType complex)
            return Array.Empty<EventScriptField>();
        if (fields.TryGetValue(type, out IReadOnlyList<EventScriptField> cached))
            return cached;

        List<EventScriptField> result = new();
        foreach (XmlSchemaAttribute attribute in complex.AttributeUses.Values)
            if (attribute.Use != XmlSchemaUse.Prohibited)
                result.Add(new EventScriptField(attribute));
        int order = 0;
        ReadChildren(complex.ContentTypeParticle, result, ref order, false);
        if (complex.Name == "TriggersType")
            result.RemoveAll(field => DeprecatedTrigger(field.Name) != null);
        fields[type] = result;
        return result;
    }

    /// <summary>
    /// Finds the concrete trigger registered for an XML element or its read alias.
    /// </summary>
    /// <param name="name">The authored trigger name.</param>
    /// <returns>The trigger type, or null for unknown names.</returns>
    internal static Type TriggerType(string name) =>
        SerializationMetadata
            .GetTypes(name)
            .FirstOrDefault(candidate =>
                !candidate.IsAbstract && typeof(GameTrigger).IsAssignableFrom(candidate)
            );

    /// <summary>
    /// Resolves a deprecated trigger name for editing older drafts.
    /// </summary>
    /// <param name="name">The authored element name.</param>
    /// <returns>The underlying trigger type for a deprecated name, otherwise null.</returns>
    internal static Type DeprecatedTrigger(string name) =>
        TriggerType(name) is Type type && SerializationMetadata.IsDeprecatedAlias(type, name)
            ? type
            : null;

    /// <summary>
    /// Looks up a child declaration in its owning type.
    /// </summary>
    /// <param name="type">The owning type.</param>
    /// <param name="name">The child element name.</param>
    /// <returns>The matched declaration, or null.</returns>
    internal EventScriptField Child(XmlSchemaType type, string name)
    {
        // Existing drafts may use a legacy name omitted from the trigger picker.
        if (type?.Name == "TriggersType" && name != null && DeprecatedTrigger(name) is Type trigger)
            name = SerializationMetadata.GetElementName(trigger);
        return Fields(type).FirstOrDefault(field => !field.IsAttribute && field.Name == name);
    }

    /// <summary>
    /// Identifies a single XML wrapper whose entire content occupies one authoring slot.
    /// </summary>
    /// <param name="field">The declaration at the containing block's position.</param>
    /// <returns>Whether to offer the wrapper's entries directly on its owning block.</returns>
    internal bool IsSlotWrapper(EventScriptField field)
    {
        if (field.IsAttribute || field.IsScalar || field.Repeats || field.Choice != null)
            return false;
        IReadOnlyList<EventScriptField> children = Fields(field.Type);
        return children.Count > 0
            && children.All(child => !child.IsAttribute && child.Order == children[0].Order);
    }

    /// <summary>
    /// Reads particle order and cardinality, preserving shared positions for alternative elements.
    /// </summary>
    /// <param name="particle">The current schema particle.</param>
    /// <param name="result">The fields collected so far.</param>
    /// <param name="order">The next child position.</param>
    /// <param name="repeated">Whether the particle is already in a repeating group.</param>
    /// <param name="choice">A single-selection group of sibling alternatives, if any.</param>
    /// <param name="choiceMinimum">The leading minimum of an element-only choice.</param>
    private static void ReadChildren(
        XmlSchemaParticle particle,
        List<EventScriptField> result,
        ref int order,
        bool repeated,
        XmlSchemaChoice choice = null,
        decimal? choiceMinimum = null
    )
    {
        repeated |= particle?.MaxOccurs > 1;
        switch (particle)
        {
            case XmlSchemaElement element:
                if (
                    !result.Any(field =>
                        !field.IsAttribute && field.Name == element.QualifiedName.Name
                    )
                )
                    result.Add(
                        new EventScriptField(
                            element,
                            order,
                            repeated,
                            choice,
                            choiceMinimum ?? element.MinOccurs
                        )
                    );
                order++;
                break;
            case XmlSchemaChoice alternatives:
                int nextOrder = order;
                bool elementChoice = alternatives
                    .Items.Cast<XmlSchemaObject>()
                    .All(item => item is XmlSchemaElement);
                foreach (XmlSchemaParticle alternative in alternatives.Items)
                {
                    int alternativeOrder = order;
                    ReadChildren(
                        alternative,
                        result,
                        ref alternativeOrder,
                        repeated,
                        elementChoice && !repeated ? alternatives : null,
                        elementChoice ? alternatives.MinOccurs : null
                    );
                    nextOrder = Math.Max(nextOrder, alternativeOrder);
                }
                order = nextOrder;
                break;
            case XmlSchemaGroupBase group:
                foreach (XmlSchemaParticle child in group.Items)
                    ReadChildren(child, result, ref order, repeated);
                break;
            case XmlSchemaGroupRef reference:
                ReadChildren(
                    reference.Particle,
                    result,
                    ref order,
                    repeated,
                    choice,
                    choiceMinimum
                );
                break;
        }
    }
}
