using System;
using System.Linq;
using System.Xml;
using System.Xml.Schema;
using Rebellion.Game.Scripting;

/// <summary>
/// Adds newly published result fields to the installed event schema in memory.
/// Standalone XML tools can still validate the shipped schema without the game.
/// </summary>
public static class GameEventSchema
{
    /// <summary>
    /// Loads the event schema shared by the editor and content loader.
    /// </summary>
    /// <param name="reader">Installed schema.</param>
    /// <returns>The compiled schema including the current result catalog.</returns>
    public static XmlSchemaSet Load(XmlReader reader)
    {
        var schema = XmlSchema.Read(reader, null);
        var types = schema.Items.OfType<XmlSchemaType>().ToDictionary(t => t.Name);
        if (
            types.TryGetValue("TriggersType", out var triggers)
            && triggers is XmlSchemaComplexType { Particle: XmlSchemaChoice choices }
            && types.TryGetValue("TriggerArgumentType", out var arguments)
            && arguments is XmlSchemaSimpleType { Content: XmlSchemaSimpleTypeRestriction names }
        )
        {
            var known = names
                .Facets.OfType<XmlSchemaEnumerationFacet>()
                .Select(f => f.Value)
                .ToHashSet();
            foreach (
                var contract in ResultContract.All.Values.OrderBy(
                    c => c.Name,
                    StringComparer.Ordinal
                )
            )
            {
                foreach (string name in contract.Arguments.Keys)
                    if (known.Add(name))
                        names.Facets.Add(new XmlSchemaEnumerationFacet { Value = name });
                string typeName = contract.Name + "TriggerType";
                if (!types.TryGetValue(typeName, out var existing))
                {
                    var sequence = new XmlSchemaSequence();
                    sequence.Items.Add(
                        new XmlSchemaElement
                        {
                            Name = "Bindings",
                            SchemaTypeName = new XmlQualifiedName("TriggerArgumentBindingsType"),
                            MinOccurs = 0,
                        }
                    );
                    var subscription = new XmlSchemaComplexType
                    {
                        Name = typeName,
                        Particle = sequence,
                    };
                    subscription.Attributes.Add(Filter("SourceEventInstanceID", typeof(string)));
                    schema.Items.Add(subscription);
                    existing = subscription;
                }
                if (!choices.Items.OfType<XmlSchemaElement>().Any(e => e.Name == contract.Name))
                    choices.Items.Add(
                        new XmlSchemaElement
                        {
                            Name = contract.Name,
                            SchemaTypeName = new XmlQualifiedName(typeName),
                        }
                    );
                var complex = (XmlSchemaComplexType)existing;
                if (
                    contract.SupportsParticipants
                    && complex.Particle is XmlSchemaSequence children
                    && !children.Items.OfType<XmlSchemaElement>().Any(e => e.Name == "Participants")
                )
                    children.Items.Insert(
                        0,
                        new XmlSchemaElement
                        {
                            Name = "Participants",
                            SchemaTypeName = new XmlQualifiedName(
                                "MissionParticipantSelectorsType"
                            ),
                            MinOccurs = 0,
                        }
                    );
                var attributes = complex.Attributes;
                foreach (var filter in contract.Filters)
                    if (!attributes.OfType<XmlSchemaAttribute>().Any(a => a.Name == filter.Key))
                        attributes.Add(Filter(filter.Key, filter.Value.Type));
            }
        }
        XmlSchemaSet schemas = new();
        schemas.Add(schema);
        schemas.Compile();
        return schemas;
    }

    /// <summary>
    /// Describes an additional scalar filter using its published value type.
    /// </summary>
    /// <param name="name">XML attribute name.</param>
    /// <param name="type">Scalar result property type.</param>
    /// <returns>The validation rule for the filter.</returns>
    private static XmlSchemaAttribute Filter(string name, Type type)
    {
        XmlSchemaAttribute attribute = new() { Name = name };
        if (type.IsEnum)
        {
            var restriction = new XmlSchemaSimpleTypeRestriction
            {
                BaseTypeName = new XmlQualifiedName("string", XmlSchema.Namespace),
            };
            foreach (string value in Enum.GetNames(type))
                restriction.Facets.Add(new XmlSchemaEnumerationFacet { Value = value });
            attribute.SchemaType = new XmlSchemaSimpleType { Content = restriction };
        }
        else if (type == typeof(string))
            attribute.SchemaTypeName = new XmlQualifiedName("NonBlankStringType");
        else
            attribute.SchemaTypeName = XmlSchemaType
                .GetBuiltInSimpleType(
                    type == typeof(bool) ? XmlTypeCode.Boolean
                    : type == typeof(int) ? XmlTypeCode.Int
                    : throw new InvalidOperationException(
                        $"Unsupported result filter type '{type}'."
                    )
                )
                .QualifiedName;
        return attribute;
    }
}
