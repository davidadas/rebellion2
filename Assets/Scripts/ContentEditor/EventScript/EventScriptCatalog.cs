using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;
using Rebellion.Util.Serialization;

/// <summary>
/// Enumerates every authored event building block the serializer recognizes so the editor can
/// offer them as a guided palette instead of requiring authors to know the underlying XML.
/// </summary>
/// <remarks>
/// The catalog reflects the concrete scripting type hierarchy at load time, so new triggers,
/// conditionals, actions, and selectors appear automatically without touching the editor.
/// </remarks>
internal static class EventScriptCatalog
{
    private static readonly object _gate = new object();
    private static EventScriptBlock[] _triggers;
    private static EventScriptBlock[] _conditionals;
    private static EventScriptBlock[] _actions;
    private static EventScriptBlock[] _selectors;
    private static EventScriptBlock[] _schedules;
    private static Dictionary<string, EventScriptBlock> _byElementName;

    /// <summary>
    /// Gets the triggers that can start a trigger-driven event.
    /// </summary>
    internal static IReadOnlyList<EventScriptBlock> Triggers
    {
        get
        {
            EnsureBuilt();
            return _triggers;
        }
    }

    /// <summary>
    /// Gets the conditionals that gate an event or a nested branch.
    /// </summary>
    internal static IReadOnlyList<EventScriptBlock> Conditionals
    {
        get
        {
            EnsureBuilt();
            return _conditionals;
        }
    }

    /// <summary>
    /// Gets the actions an event can perform when it activates.
    /// </summary>
    internal static IReadOnlyList<EventScriptBlock> Actions
    {
        get
        {
            EnsureBuilt();
            return _actions;
        }
    }

    /// <summary>
    /// Gets the selectors that resolve the scene nodes an action or binding operates on.
    /// </summary>
    internal static IReadOnlyList<EventScriptBlock> Selectors
    {
        get
        {
            EnsureBuilt();
            return _selectors;
        }
    }

    /// <summary>
    /// Gets the mutually exclusive schedule kinds a scheduled event chooses between.
    /// </summary>
    internal static IReadOnlyList<EventScriptBlock> Schedules
    {
        get
        {
            EnsureBuilt();
            return _schedules;
        }
    }

    /// <summary>
    /// Finds the catalog block for a serialized element name.
    /// </summary>
    /// <param name="elementName">The serialized XML element name, such as "SendMessage".</param>
    /// <returns>The matching block, or null when no block is registered under the name.</returns>
    internal static EventScriptBlock FindByElementName(string elementName)
    {
        if (string.IsNullOrEmpty(elementName))
            return null;
        EnsureBuilt();
        return _byElementName.TryGetValue(elementName, out EventScriptBlock block) ? block : null;
    }

    /// <summary>
    /// Builds the catalog once on first access and reuses it for the remainder of the session.
    /// </summary>
    private static void EnsureBuilt()
    {
        if (_byElementName != null)
            return;
        lock (_gate)
        {
            if (_byElementName != null)
                return;

            _triggers = BuildBlocks(typeof(GameTrigger), EventScriptBlockKind.Trigger);
            _conditionals = BuildBlocks(typeof(GameConditional), EventScriptBlockKind.Conditional);
            _actions = BuildBlocks(typeof(GameAction), EventScriptBlockKind.Action);
            _selectors = BuildBlocks(typeof(GameSelector), EventScriptBlockKind.Selector);
            _schedules = BuildScheduleBlocks();

            Dictionary<string, EventScriptBlock> index = new Dictionary<string, EventScriptBlock>(
                StringComparer.Ordinal
            );
            foreach (
                EventScriptBlock block in _triggers
                    .Concat(_conditionals)
                    .Concat(_actions)
                    .Concat(_selectors)
                    .Concat(_schedules)
            )
                index[block.ElementName] = block;
            _byElementName = index;
        }
    }

    /// <summary>
    /// Builds the ordered palette blocks for every concrete subtype of one scripting base type.
    /// </summary>
    /// <param name="baseType">The abstract scripting base type to enumerate.</param>
    /// <param name="kind">The palette kind recorded on each produced block.</param>
    /// <returns>The blocks sorted by display name.</returns>
    private static EventScriptBlock[] BuildBlocks(Type baseType, EventScriptBlockKind kind)
    {
        return baseType
            .Assembly.GetTypes()
            .Where(type => IsConcreteSubtype(type, baseType))
            .Select(type => CreateBlock(type, kind))
            .OrderBy(block => block.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Builds the schedule blocks from the mutually exclusive slots on the schedule container.
    /// </summary>
    /// <returns>One block per schedule slot, in declared order.</returns>
    private static EventScriptBlock[] BuildScheduleBlocks()
    {
        List<EventScriptBlock> blocks = new List<EventScriptBlock>();
        foreach (PropertyInfo slot in typeof(GameEventSchedule).GetProperties())
        {
            Type slotType = slot.PropertyType;
            if (!TypeHelper.HasAttribute<PersistableObjectAttribute>(slotType))
                continue;
            blocks.Add(CreateBlock(slotType, EventScriptBlockKind.Schedule, slot.Name));
        }
        return blocks.ToArray();
    }

    /// <summary>
    /// Determines whether a type is an instantiable subtype worth offering in the palette.
    /// </summary>
    /// <param name="type">The candidate type.</param>
    /// <param name="baseType">The scripting base type.</param>
    /// <returns>True when the type is a concrete, non-generic descendant of the base type.</returns>
    private static bool IsConcreteSubtype(Type type, Type baseType)
    {
        return type != baseType
            && baseType.IsAssignableFrom(type)
            && !type.IsAbstract
            && !type.IsGenericTypeDefinition
            && TypeHelper.HasAttribute<PersistableObjectAttribute>(type);
    }

    /// <summary>
    /// Creates a single palette block describing one scripting type and its editable fields.
    /// </summary>
    /// <param name="type">The concrete scripting type.</param>
    /// <param name="kind">The palette kind for the block.</param>
    /// <param name="elementNameOverride">An explicit element name for schedule slots, or null to use the serialized name.</param>
    /// <returns>The populated block.</returns>
    private static EventScriptBlock CreateBlock(
        Type type,
        EventScriptBlockKind kind,
        string elementNameOverride = null
    )
    {
        string elementName = elementNameOverride ?? SerializationMetadata.GetElementName(type);
        return new EventScriptBlock(
            kind,
            elementName,
            EventScriptNaming.Humanize(elementName),
            EventScriptNaming.Categorize(kind, elementName),
            type,
            BuildFields(type)
        );
    }

    /// <summary>
    /// Describes the persistable members of a scripting type as editable fields.
    /// </summary>
    /// <param name="type">The scripting type whose members are described.</param>
    /// <returns>The editable fields in declared order.</returns>
    private static EventScriptField[] BuildFields(Type type)
    {
        List<EventScriptField> fields = new List<EventScriptField>();
        foreach (
            PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        )
        {
            if (!IsPersistableMember(property, property.CanRead && property.CanWrite))
                continue;
            bool isAttribute = IsAttribute(property);
            fields.Add(
                CreateField(
                    property.Name,
                    SerializedNameOf(property, isAttribute),
                    property.PropertyType,
                    isAttribute
                )
            );
        }
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!IsPersistableMember(field, true))
                continue;
            bool isAttribute = IsAttribute(field);
            fields.Add(
                CreateField(
                    field.Name,
                    SerializedNameOf(field, isAttribute),
                    field.FieldType,
                    isAttribute
                )
            );
        }
        return fields.ToArray();
    }

    /// <summary>
    /// Creates one editable field description from a member's name and declared type.
    /// </summary>
    /// <param name="memberName">The reflected member name.</param>
    /// <param name="serializedName">The serialized attribute or element name.</param>
    /// <param name="memberType">The declared member type.</param>
    /// <param name="isAttribute">Whether the member serializes as an XML attribute.</param>
    /// <returns>The classified field.</returns>
    private static EventScriptField CreateField(
        string memberName,
        string serializedName,
        Type memberType,
        bool isAttribute
    )
    {
        Type underlying = Nullable.GetUnderlyingType(memberType) ?? memberType;
        bool isOptional = Nullable.GetUnderlyingType(memberType) != null || !memberType.IsValueType;

        Type childType = SerializationMetadata.GetCollectionItemType(memberType);
        if (childType != null)
            return new EventScriptField(
                memberName,
                serializedName,
                EventScriptNaming.Humanize(memberName),
                ClassifyChildKind(childType),
                memberType,
                childType,
                true,
                Array.Empty<string>(),
                false
            );

        EventScriptFieldKind kind = ClassifyScalarKind(underlying, memberName);
        string[] options =
            kind == EventScriptFieldKind.Enum ? Enum.GetNames(underlying) : Array.Empty<string>();
        return new EventScriptField(
            memberName,
            serializedName,
            EventScriptNaming.Humanize(memberName),
            kind,
            memberType,
            underlying,
            isOptional,
            options,
            isAttribute
        );
    }

    /// <summary>
    /// Resolves the serialized name of a member from its persistable attributes.
    /// </summary>
    /// <param name="member">The reflected member.</param>
    /// <param name="isAttribute">Whether the member serializes as an XML attribute.</param>
    /// <returns>The serialized name, defaulting to the member name.</returns>
    private static string SerializedNameOf(MemberInfo member, bool isAttribute)
    {
        if (isAttribute)
        {
            string attributeName = member.GetCustomAttribute<PersistableAttributeAttribute>()?.Name;
            return string.IsNullOrEmpty(attributeName) ? member.Name : attributeName;
        }
        string elementName = member.GetCustomAttribute<PersistableMemberAttribute>()?.Name;
        return string.IsNullOrEmpty(elementName) ? member.Name : elementName;
    }

    /// <summary>
    /// Classifies a collection member by the scripting role of its item type.
    /// </summary>
    /// <param name="childType">The collection item type.</param>
    /// <returns>The child field kind.</returns>
    private static EventScriptFieldKind ClassifyChildKind(Type childType)
    {
        if (typeof(GameConditional).IsAssignableFrom(childType))
            return EventScriptFieldKind.ChildConditionals;
        if (typeof(GameAction).IsAssignableFrom(childType))
            return EventScriptFieldKind.ChildActions;
        if (typeof(GameSelector).IsAssignableFrom(childType))
            return EventScriptFieldKind.ChildSelectors;
        if (typeof(GameBinding).IsAssignableFrom(childType))
            return EventScriptFieldKind.ChildBindings;
        return EventScriptFieldKind.ChildObjects;
    }

    /// <summary>
    /// Classifies a scalar member by its type and naming convention.
    /// </summary>
    /// <param name="underlying">The non-nullable member type.</param>
    /// <param name="memberName">The declaring member name.</param>
    /// <returns>The scalar field kind.</returns>
    private static EventScriptFieldKind ClassifyScalarKind(Type underlying, string memberName)
    {
        if (underlying == typeof(bool))
            return EventScriptFieldKind.Boolean;
        if (underlying.IsEnum)
            return EventScriptFieldKind.Enum;
        if (underlying == typeof(int) || underlying == typeof(long))
            return EventScriptFieldKind.Integer;
        if (underlying == typeof(double) || underlying == typeof(float))
            return EventScriptFieldKind.Number;
        if (underlying == typeof(string))
            return EventScriptNaming.LooksLikeReference(memberName)
                ? EventScriptFieldKind.Reference
                : EventScriptFieldKind.Text;
        if (TypeHelper.HasAttribute<PersistableObjectAttribute>(underlying))
            return EventScriptFieldKind.Nested;
        return EventScriptFieldKind.Text;
    }

    /// <summary>
    /// Determines whether a member participates in serialization and should be offered for editing.
    /// </summary>
    /// <param name="member">The reflected member.</param>
    /// <param name="isWritable">Whether the member can be assigned during deserialization.</param>
    /// <returns>True when the member is persisted and editable.</returns>
    private static bool IsPersistableMember(MemberInfo member, bool isWritable)
    {
        if (member.IsDefined(typeof(PersistableIgnoreAttribute), true))
            return false;
        if (member.IsDefined(typeof(PersistableAttributeAttribute), true))
            return true;
        if (member.IsDefined(typeof(PersistableMemberAttribute), true))
            return true;
        return isWritable;
    }

    /// <summary>
    /// Determines whether a member serializes as an XML attribute rather than a child element.
    /// </summary>
    /// <param name="member">The reflected member.</param>
    /// <returns>True when the member is an attribute.</returns>
    private static bool IsAttribute(MemberInfo member)
    {
        return member.IsDefined(typeof(PersistableAttributeAttribute), true);
    }
}
