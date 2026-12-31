using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Resolves editor field types from the same member metadata used by content deserialization.
/// </summary>
internal static class ContentPackEditorFieldSchema
{
    internal static readonly string[] MissionIDs =
    {
        MissionTypeIDs.Abduction,
        MissionTypeIDs.Assassination,
        MissionTypeIDs.DeathStarSabotage,
        MissionTypeIDs.Diplomacy,
        MissionTypeIDs.Espionage,
        MissionTypeIDs.InciteUprising,
        MissionTypeIDs.JediTraining,
        MissionTypeIDs.Reconnaissance,
        MissionTypeIDs.Recruitment,
        MissionTypeIDs.Rescue,
        MissionTypeIDs.Research,
        MissionTypeIDs.Sabotage,
        MissionTypeIDs.SubdueUprising,
    };

    /// <summary>
    /// Resolves the concrete data type represented by an authored record.
    /// </summary>
    /// <param name="record">The record root.</param>
    /// <returns>The known type, or null for an unregistered extension.</returns>
    internal static Type GetRecordType(XElement record)
    {
        Type definition = record.Name.LocalName switch
        {
            "ContentPack" or ContentPackageManifest.RootName => typeof(ContentPackDefinition),
            "Faction" when record.Element("FactionDataPath") != null =>
                typeof(ContentFactionDefinition),
            "Scenario" => typeof(ContentScenarioDefinition),
            "SpecialForce" => typeof(SpecialForces),
            _ => null,
        };
        if (definition != null)
            return definition;
        IReadOnlyList<Type> types = SerializationMetadata.GetTypes(record.Name.LocalName);
        return types.Count == 1 ? types[0] : null;
    }

    /// <summary>
    /// Resolves one element's serialized value type through its owning members and collections.
    /// </summary>
    /// <param name="record">The record root.</param>
    /// <param name="element">The element to inspect.</param>
    /// <param name="attribute">The optional XML attribute being edited.</param>
    /// <returns>The known member type, or null for an unregistered extension.</returns>
    internal static Type GetValueType(
        XElement record,
        XElement element,
        XAttribute attribute = null
    )
    {
        Type current = GetRecordType(record);
        if (current == null)
            return null;
        foreach (
            XElement node in element.AncestorsAndSelf().TakeWhile(node => node != record).Reverse()
        )
        {
            current = GetChildType(current, node);
            if (current == null)
                return null;
        }
        if (attribute == null)
            return current;
        return SerializationMetadata.GetAttributeType(current, attribute.Name.LocalName);
    }

    /// <summary>
    /// Resolves a collection item through the serializer's public metadata contract.
    /// </summary>
    /// <param name="type">The possible collection type.</param>
    /// <returns>The item type, or null for a scalar or dictionary.</returns>
    internal static Type GetItemType(Type type) =>
        SerializationMetadata.GetCollectionItemType(type);

    /// <summary>
    /// Gets the XML item name declared for one scalar collection member.
    /// </summary>
    /// <param name="record">The record root.</param>
    /// <param name="element">The collection element.</param>
    /// <returns>The declared item name, or null when the collection type is unknown.</returns>
    internal static XName GetItemName(XElement record, XElement element)
    {
        XElement parent = element.Parent ?? record;
        Type parentType = parent == record ? GetRecordType(record) : GetValueType(record, parent);
        string itemName =
            parentType == null
                ? null
                : SerializationMetadata.GetCollectionItemName(parentType, element.Name.LocalName);
        if (!string.IsNullOrWhiteSpace(itemName))
            return itemName;
        Type itemType = GetItemType(GetValueType(record, element));
        return itemType == null ? null : SerializationMetadata.GetElementName(itemType);
    }

    /// <summary>
    /// Validates scalar conversions, enum members, and combinations of declared flags.
    /// </summary>
    /// <param name="value">The proposed value.</param>
    /// <param name="type">The declared scalar type.</param>
    internal static void ValidateScalar(string value, Type type)
    {
        if (type == null || !TypeHelper.IsScalar(type))
            return;
        try
        {
            object parsed = TypeHelper.ConvertToScalar(value, type);
            if (type.IsEnum && !IsDefinedEnumValue(type, parsed) || parsed is OfficerTraitStat.None)
                throw new ArgumentException("Choose a listed value.");
        }
        catch (Exception exception)
            when (exception is FormatException or OverflowException or ArgumentException)
        {
            throw new ArgumentException(
                type.IsEnum
                    ? $"'{value}' is not an available option. Choose a value from the list."
                    : $"'{value}' is not a valid value.",
                exception
            );
        }
    }

    /// <summary>
    /// Accepts declared enum members and flag combinations without undefined bits.
    /// </summary>
    /// <param name="type">The declared enum type.</param>
    /// <param name="value">The parsed enum value.</param>
    /// <returns>True when the value contains only declared members or flags.</returns>
    private static bool IsDefinedEnumValue(Type type, object value)
    {
        if (Enum.IsDefined(type, value))
            return true;
        if (!type.IsDefined(typeof(FlagsAttribute), false))
            return false;
        ulong declaredBits = 0;
        foreach (object member in Enum.GetValues(type))
            declaredBits |= GetEnumBits(member);
        return (GetEnumBits(value) & ~declaredBits) == 0;
    }

    /// <summary>
    /// Preserves signed and unsigned enum bits without overflowing their underlying values.
    /// </summary>
    /// <param name="value">The enum value to inspect.</param>
    /// <returns>The enum's bits represented as an unsigned integer.</returns>
    private static ulong GetEnumBits(object value) =>
        Enum.GetUnderlyingType(value.GetType()) == typeof(ulong)
            ? Convert.ToUInt64(value)
            : unchecked((ulong)Convert.ToInt64(value));

    /// <summary>
    /// Resolves one member, dictionary component, collection item, or polymorphic wrapper.
    /// </summary>
    /// <param name="parentType">The containing value type.</param>
    /// <param name="element">The authored child.</param>
    /// <returns>The resolved child type, or null when unknown.</returns>
    private static Type GetChildType(Type parentType, XElement element)
    {
        parentType = Nullable.GetUnderlyingType(parentType) ?? parentType;
        if (parentType == typeof(MainMenuLayout) && element.Name == "Control")
            return typeof(MainMenuControlLayout);
        if (TypeHelper.IsDictionary(parentType))
            return typeof(KeyValuePair<,>).MakeGenericType(parentType.GetGenericArguments());
        if (
            parentType.IsGenericType
            && parentType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
        )
            return element.Name.LocalName switch
            {
                "Key" => parentType.GetGenericArguments()[0],
                "Value" => parentType.GetGenericArguments()[1],
                _ => null,
            };
        Type itemType = GetItemType(parentType);
        if (itemType != null)
        {
            if (element.Name.LocalName.StartsWith("ArrayOf", StringComparison.Ordinal))
                return parentType;
            return itemType.IsAbstract || itemType.IsInterface
                ? SerializationMetadata
                    .GetTypes(element.Name.LocalName)
                    .SingleOrDefault(itemType.IsAssignableFrom)
                    ?? itemType
                : itemType;
        }
        Type memberType = SerializationMetadata.GetElementType(parentType, element.Name.LocalName);
        if (memberType != null)
            return memberType;
        if (element.Name.LocalName == parentType.Name)
            return parentType;
        return SerializationMetadata
            .GetTypes(element.Name.LocalName)
            .SingleOrDefault(type => parentType.IsAssignableFrom(type));
    }
}
