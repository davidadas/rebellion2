using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Xml.Serialization;

namespace Rebellion.Util.Serialization
{
    /// <summary>
    /// Describes the types and members recognized by the XML serializer without exposing its caches.
    /// </summary>
    public static class SerializationMetadata
    {
        /// <summary>
        /// Looks up the collection name for a read alias that supplied a single value.
        /// </summary>
        /// <param name="type">The type that owns the collection.</param>
        /// <param name="name">The authored XML element name.</param>
        /// <returns>The collection's write name for a single-item alias, otherwise null.</returns>
        public static string GetSingleItemCollectionName(Type type, string name)
        {
            if (
                type == null
                || TypeHelper.IsEnumerable(type)
                || !ReflectionHelper
                    .GetElementMemberLookup(type)
                    .TryGetValue(name, out MemberInfo member)
                || !IsSingleItemAlias(member, name)
            )
                return null;
            return member.GetCustomAttribute<PersistableMemberAttribute>()?.Name ?? member.Name;
        }

        /// <summary>
        /// Checks whether an element uses an explicitly declared single-item spelling.
        /// </summary>
        /// <param name="member">The persisted collection.</param>
        /// <param name="name">The XML element being read.</param>
        /// <returns>True when the element holds one item directly.</returns>
        internal static bool IsSingleItemAlias(MemberInfo member, string name) =>
            ReflectionHelper
                .GetReadAliases(member)
                .Any(alias => alias.SingleItem && alias.Name == name);

        /// <summary>
        /// Resolves element and attribute aliases to one persisted member identity.
        /// </summary>
        /// <param name="type">The containing object type.</param>
        /// <param name="name">The accepted XML member name.</param>
        /// <returns>The member identity, or null for an unknown member.</returns>
        public static string GetMemberIdentity(Type type, string name)
        {
            if (type == null || TypeHelper.IsEnumerable(type))
                return null;
            if (
                ReflectionHelper
                    .GetElementMemberLookup(type)
                    .TryGetValue(name, out MemberInfo member)
            )
                return member.Name;
            return ReflectionHelper
                .GetPersistableAttributeMap(type, ReflectionHelper.OperationType.Read)
                .TryGetValue(name, out member)
                ? member.Name
                : null;
        }

        /// <summary>
        /// Finds registered types using their serialized element name.
        /// </summary>
        /// <param name="elementName">The serialized object name.</param>
        /// <returns>An independent list of matching types.</returns>
        public static IReadOnlyList<Type> GetTypes(string elementName) =>
            ReflectionHelper.GetPersistableTypes(elementName).ToArray();

        /// <summary>
        /// Resolves a deprecated class alias to the element name written by the serializer.
        /// </summary>
        /// <param name="name">The authored XML element name.</param>
        /// <returns>The current name, or null for ambiguous or non-deprecated names.</returns>
        public static string GetDeprecatedAliasReplacement(string name)
        {
            var types = ReflectionHelper.GetPersistableTypes(name);
            if (types.Count != 1)
                return null;
            Type type = types[0];
            return ReflectionHelper
                .GetReadAliases(type)
                .Any(alias => alias.Deprecated && alias.Name == name)
                ? GetElementName(type)
                : null;
        }

        /// <summary>
        /// Gets the serialized element name of one registered type.
        /// </summary>
        /// <param name="type">The serialized object type.</param>
        /// <returns>The declared XML element name.</returns>
        public static string GetElementName(Type type) =>
            ReflectionHelper.GetPersistableElementName(type);

        /// <summary>
        /// Gets the value type read from one named child element.
        /// </summary>
        /// <param name="type">The containing type.</param>
        /// <param name="elementName">The serialized child name.</param>
        /// <returns>The declared value type, or null for an unknown member.</returns>
        public static Type GetElementType(Type type, string elementName)
        {
            MemberInfo inline = ReflectionHelper.GetInlineCollectionMember(
                type,
                ReflectionHelper.OperationType.Read
            );
            if (
                ReflectionHelper
                    .GetElementMemberLookup(type)
                    .TryGetValue(elementName, out MemberInfo member)
            )
                return member == inline ? null : ReflectionHelper.GetMemberType(member);
            if (inline == null)
                return null;

            Type item = GetCollectionItemType(ReflectionHelper.GetMemberType(inline));
            if (!item.IsAbstract && !item.IsInterface)
                return ReflectionHelper.MatchesPersistableName(item, elementName) ? item : null;

            return ReflectionHelper.GetPersistableTypes(elementName).Any(item.IsAssignableFrom)
                ? XmlDeserializer.ResolveActualType(item, elementName, default)
                : null;
        }

        /// <summary>
        /// Gets the value type read from one named attribute.
        /// </summary>
        /// <param name="type">The containing type.</param>
        /// <param name="attributeName">The serialized attribute name.</param>
        /// <returns>The declared value type, or null for an unknown attribute.</returns>
        public static Type GetAttributeType(Type type, string attributeName)
        {
            if (type == typeof(Vector3) || type == typeof(Vector3?))
                return attributeName is nameof(Vector3.X) or nameof(Vector3.Y) or nameof(Vector3.Z)
                    ? typeof(float)
                    : null;
            return ReflectionHelper
                .GetPersistableAttributeMap(type, ReflectionHelper.OperationType.Read)
                .TryGetValue(attributeName, out MemberInfo member)
                ? ReflectionHelper.GetMemberType(member)
                : null;
        }

        /// <summary>
        /// Gets an explicitly declared item name for a collection member.
        /// </summary>
        /// <param name="type">The containing type.</param>
        /// <param name="elementName">The collection element name.</param>
        /// <returns>The declared item name, or null when the serializer uses a type-derived name.</returns>
        public static string GetCollectionItemName(Type type, string elementName)
        {
            if (
                !ReflectionHelper
                    .GetElementMemberLookup(type)
                    .TryGetValue(elementName, out MemberInfo member)
            )
                return null;
            return member.GetCustomAttribute<PersistableCollectionItemAttribute>()?.Name
                ?? member.GetCustomAttribute<XmlArrayItemAttribute>()?.ElementName;
        }

        /// <summary>
        /// Resolves the element type of a supported array or generic collection.
        /// </summary>
        /// <param name="type">The possible collection type.</param>
        /// <returns>The item type, or null for scalar and dictionary types.</returns>
        public static Type GetCollectionItemType(Type type)
        {
            if (type == null || !TypeHelper.IsEnumerable(type) || TypeHelper.IsDictionary(type))
                return null;
            if (type.IsArray)
                return type.GetElementType();
            return type.GetGenericArguments().FirstOrDefault()
                ?? type.GetInterfaces()
                    .Where(candidate =>
                        candidate.IsGenericType
                        && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                    )
                    .Select(candidate => candidate.GetGenericArguments()[0])
                    .FirstOrDefault();
        }
    }
}
