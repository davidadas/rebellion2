using System;
using System.Collections.Generic;

/// <summary>
/// Identifies the authoring role a catalog block plays within an event definition.
/// </summary>
internal enum EventScriptBlockKind
{
    Trigger,
    Conditional,
    Action,
    Selector,
    Schedule,
}

/// <summary>
/// Identifies how an editable field should be presented and validated.
/// </summary>
internal enum EventScriptFieldKind
{
    Text,
    Reference,
    Integer,
    Number,
    Boolean,
    Enum,
    Nested,
    ChildConditionals,
    ChildActions,
    ChildSelectors,
    ChildBindings,
    ChildObjects,
}

/// <summary>
/// Describes one editable member of an event building block so the editor can render a control
/// without the author knowing the field's serialized name or type.
/// </summary>
internal sealed class EventScriptField
{
    /// <summary>
    /// Gets the reflected member name on the scripting type.
    /// </summary>
    internal string MemberName { get; }

    /// <summary>
    /// Gets the serialized XML attribute or element name used when reading and writing the field.
    /// </summary>
    internal string SerializedName { get; }

    /// <summary>
    /// Gets the human-readable label shown beside the field control.
    /// </summary>
    internal string DisplayName { get; }

    /// <summary>
    /// Gets the presentation and validation kind for the field.
    /// </summary>
    internal EventScriptFieldKind Kind { get; }

    /// <summary>
    /// Gets the declared member type, including any nullable wrapper.
    /// </summary>
    internal Type MemberType { get; }

    /// <summary>
    /// Gets the unwrapped scalar type, or the collection item type for child fields.
    /// </summary>
    internal Type ValueType { get; }

    /// <summary>
    /// Gets whether the field may be left unset.
    /// </summary>
    internal bool IsOptional { get; }

    /// <summary>
    /// Gets the enumeration option names, or an empty list for non-enumeration fields.
    /// </summary>
    internal IReadOnlyList<string> EnumOptions { get; }

    /// <summary>
    /// Gets whether the field serializes as an XML attribute rather than a child element.
    /// </summary>
    internal bool IsAttribute { get; }

    /// <summary>
    /// Creates an editable field description.
    /// </summary>
    /// <param name="memberName">The reflected member name.</param>
    /// <param name="serializedName">The serialized attribute or element name.</param>
    /// <param name="displayName">The human-readable label.</param>
    /// <param name="kind">The presentation and validation kind.</param>
    /// <param name="memberType">The declared member type.</param>
    /// <param name="valueType">The unwrapped scalar or collection item type.</param>
    /// <param name="isOptional">Whether the field may be left unset.</param>
    /// <param name="enumOptions">The enumeration option names, or an empty list.</param>
    /// <param name="isAttribute">Whether the field serializes as an XML attribute.</param>
    internal EventScriptField(
        string memberName,
        string serializedName,
        string displayName,
        EventScriptFieldKind kind,
        Type memberType,
        Type valueType,
        bool isOptional,
        IReadOnlyList<string> enumOptions,
        bool isAttribute
    )
    {
        MemberName = memberName;
        SerializedName = serializedName;
        DisplayName = displayName;
        Kind = kind;
        MemberType = memberType;
        ValueType = valueType;
        IsOptional = isOptional;
        EnumOptions = enumOptions;
        IsAttribute = isAttribute;
    }
}

/// <summary>
/// Describes one authored event building block and the editable fields it exposes, so the editor
/// can present the block as a guided form rather than raw XML.
/// </summary>
internal sealed class EventScriptBlock
{
    /// <summary>
    /// Gets the authoring role the block plays within an event.
    /// </summary>
    internal EventScriptBlockKind Kind { get; }

    /// <summary>
    /// Gets the serialized XML element name for the block.
    /// </summary>
    internal string ElementName { get; }

    /// <summary>
    /// Gets the human-readable block name shown in the palette.
    /// </summary>
    internal string DisplayName { get; }

    /// <summary>
    /// Gets the palette grouping the block is listed under.
    /// </summary>
    internal string Category { get; }

    /// <summary>
    /// Gets the concrete scripting type the block constructs.
    /// </summary>
    internal Type Type { get; }

    /// <summary>
    /// Gets the editable fields exposed by the block in declared order.
    /// </summary>
    internal IReadOnlyList<EventScriptField> Fields { get; }

    /// <summary>
    /// Creates a palette block description.
    /// </summary>
    /// <param name="kind">The authoring role the block plays.</param>
    /// <param name="elementName">The serialized XML element name.</param>
    /// <param name="displayName">The human-readable block name.</param>
    /// <param name="category">The palette grouping.</param>
    /// <param name="type">The concrete scripting type.</param>
    /// <param name="fields">The editable fields in declared order.</param>
    internal EventScriptBlock(
        EventScriptBlockKind kind,
        string elementName,
        string displayName,
        string category,
        Type type,
        IReadOnlyList<EventScriptField> fields
    )
    {
        Kind = kind;
        ElementName = elementName;
        DisplayName = displayName;
        Category = category;
        Type = type;
        Fields = fields;
    }
}
