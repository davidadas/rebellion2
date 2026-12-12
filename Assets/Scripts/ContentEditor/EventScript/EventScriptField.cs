using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Schema;

/// <summary>
/// Describes a field at a specific position in the event schema.
/// </summary>
internal sealed class EventScriptField
{
    internal string Name { get; }
    internal XmlSchemaType Type { get; }
    internal XmlSchemaAnnotation Annotation { get; }
    internal bool IsAttribute { get; }
    internal bool IsRequired { get; }
    internal bool Repeats { get; }
    internal decimal MinimumInSlot { get; }
    internal int Order { get; }
    internal XmlSchemaChoice Choice { get; }
    internal string DefaultValue { get; }
    internal IReadOnlyList<string> Options { get; }
    internal bool IsScalar => Type.Datatype != null;

    /// <summary>
    /// Describes an editable XML attribute.
    /// </summary>
    /// <param name="attribute">The compiled attribute declaration.</param>
    internal EventScriptField(XmlSchemaAttribute attribute)
        : this(attribute.QualifiedName.Name, attribute.AttributeSchemaType, attribute.DefaultValue)
    {
        Annotation = attribute.Annotation;
        IsAttribute = true;
        IsRequired = attribute.Use == XmlSchemaUse.Required;
    }

    /// <summary>
    /// Describes a child element in its owning particle.
    /// </summary>
    /// <param name="element">The compiled element declaration.</param>
    /// <param name="order">The element's position among siblings.</param>
    /// <param name="repeats">Whether the element can occur multiple times.</param>
    /// <param name="choice">The exclusive choice containing this element, if any.</param>
    /// <param name="minimum">The minimum number of entries in this position.</param>
    internal EventScriptField(
        XmlSchemaElement element,
        int order,
        bool repeats,
        XmlSchemaChoice choice,
        decimal minimum
    )
        : this(element.QualifiedName.Name, element.ElementSchemaType, element.DefaultValue)
    {
        Annotation = element.Annotation;
        Order = order;
        Repeats = repeats;
        Choice = choice;
        MinimumInSlot = minimum;
        IsRequired = choice == null && !repeats && minimum > 0;
    }

    /// <summary>
    /// Records the common value information for an attribute or element.
    /// </summary>
    /// <param name="name">The serialized name.</param>
    /// <param name="type">The schema type.</param>
    /// <param name="defaultValue">The default declared by the schema, if any.</param>
    private EventScriptField(string name, XmlSchemaType type, string defaultValue)
    {
        Name = name;
        Type = type;
        DefaultValue = defaultValue;
        Options =
            type.Datatype?.TypeCode == XmlTypeCode.Boolean
                ? new[] { "true", "false" }
                : GetEnumeration(type);
    }

    /// <summary>
    /// Reads the nearest explicit enumeration from a simple type's restriction chain.
    /// </summary>
    /// <param name="type">The field type.</param>
    /// <returns>The valid serialized option values.</returns>
    private static IReadOnlyList<string> GetEnumeration(XmlSchemaType type)
    {
        while (type is XmlSchemaSimpleType simple)
        {
            if (simple.Content is XmlSchemaSimpleTypeRestriction restriction)
            {
                string[] values = restriction
                    .Facets.OfType<XmlSchemaEnumerationFacet>()
                    .Select(facet => facet.Value)
                    .ToArray();
                if (values.Length > 0)
                    return values;
            }
            if (type.BaseXmlSchemaType == type)
                break;
            type = type.BaseXmlSchemaType;
        }
        return Array.Empty<string>();
    }
}
