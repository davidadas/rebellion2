using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Xml;

namespace Rebellion.Util.Serialization
{
    /// <summary>
    /// Supplies data-dependent XML names and scalar attributes.
    /// </summary>
    public interface IXmlAttributeRecord
    {
        string ElementName { get; set; }
        IEnumerable<KeyValuePair<string, object>> Attributes { get; }

        /// <summary>
        /// Parses an attribute using the selected element's contract.
        /// </summary>
        /// <param name="name">Attribute name.</param>
        /// <param name="value">Serialized value.</param>
        void ReadAttribute(string name, string value);
    }

    /// <summary>
    /// Handles serialization and deserialization of game objects to and from XML.
    /// </summary>
    public class GameSerializer
    {
        private readonly Type _type;
        private readonly GameSerializerSettings _settings;

        /// <summary>
        /// Initializes a new instance of the GameSerializer class.
        /// </summary>
        /// <param name="type">The type of object to be serialized or deserialized.</param>
        /// <param name="settings">Optional settings for the serializer.</param>
        public GameSerializer(Type type, GameSerializerSettings settings = null)
        {
            _type = type;
            _settings = settings ?? new GameSerializerSettings();
        }

        /// <summary>
        /// Serializes an object to XML and writes it to the specified stream.
        /// </summary>
        /// <param name="stream">The stream to write the serialized object to.</param>
        /// <param name="obj">The object to serialize.</param>
        public void Serialize(Stream stream, object obj)
        {
            using (XmlWriter writer = XmlWriter.Create(stream, _settings.CreateWriterSettings()))
            {
                SerializeToXmlWriter(writer, obj);
            }
        }

        /// <summary>
        /// Serializes an object to XML and writes it using the specified TextWriter.
        /// </summary>
        /// <param name="textWriter">The TextWriter to write the serialized object to.</param>
        /// <param name="obj">The object to serialize.</param>
        public void Serialize(TextWriter textWriter, object obj)
        {
            using (
                XmlWriter writer = XmlWriter.Create(textWriter, _settings.CreateWriterSettings())
            )
            {
                SerializeToXmlWriter(writer, obj);
            }
        }

        /// <summary>
        /// Deserializes an object from XML read from the specified stream.
        /// </summary>
        /// <param name="stream">The stream to read the serialized object from.</param>
        /// <returns>The deserialized object.</returns>
        public object Deserialize(Stream stream)
        {
            using (XmlReader reader = XmlReader.Create(stream, _settings.CreateReaderSettings()))
            {
                return Deserialize(reader);
            }
        }

        /// <summary>
        /// Deserializes an object from XML read using the specified TextReader.
        /// </summary>
        /// <param name="textReader">The TextReader to read the serialized object from.</param>
        /// <returns>The deserialized object.</returns>
        public object Deserialize(TextReader textReader)
        {
            using (
                XmlReader reader = XmlReader.Create(textReader, _settings.CreateReaderSettings())
            )
            {
                return Deserialize(reader);
            }
        }

        /// <summary>
        /// Deserializes an object from an in-memory XML document.
        /// </summary>
        /// <param name="document">The document to read the serialized object from.</param>
        /// <returns>The deserialized object.</returns>
        public object Deserialize(XmlDocument document)
        {
            using (XmlReader nodeReader = new XmlNodeReader(document))
            using (
                XmlReader reader = XmlReader.Create(nodeReader, _settings.CreateReaderSettings())
            )
            {
                return Deserialize(reader);
            }
        }

        /// <summary>
        /// Deserializes an object from a complete defaults document layered with a sparse
        /// overlay document. Matched leaf values are replaced, matched branches merge
        /// recursively, unmatched overlay elements are appended, and collections replace
        /// wholesale. Neither input document is modified.
        /// </summary>
        /// <param name="defaults">The complete defaults document.</param>
        /// <param name="overlay">The sparse overlay document applied over the defaults.</param>
        /// <returns>The deserialized object.</returns>
        public object Deserialize(XmlDocument defaults, XmlDocument overlay)
        {
            return Deserialize(Compose(defaults, overlay));
        }

        /// <summary>
        /// Composes legacy sparse XML without deserializing or validating the intermediate result.
        /// </summary>
        /// <param name="defaults">The complete defaults document.</param>
        /// <param name="overlay">The sparse document applied over the defaults.</param>
        /// <returns>An independent composed document.</returns>
        public XmlDocument Compose(XmlDocument defaults, XmlDocument overlay)
        {
            XmlElement defaultsRoot =
                defaults?.DocumentElement
                ?? throw new InvalidDataException("A defaults document root element is required.");
            XmlElement overlayRoot =
                overlay?.DocumentElement
                ?? throw new InvalidDataException("An overlay document root element is required.");
            if (
                !string.Equals(defaultsRoot.Name, overlayRoot.Name, StringComparison.Ordinal)
                && !(
                    ReflectionHelper.MatchesPersistableName(_type, defaultsRoot.Name)
                    && ReflectionHelper.MatchesPersistableName(_type, overlayRoot.Name)
                )
            )
            {
                throw new InvalidDataException(
                    $"Overlay root '{overlayRoot.Name}' does not match defaults root '{defaultsRoot.Name}'."
                );
            }

            XmlDocument merged = (XmlDocument)defaults.CloneNode(true);
            MergeElement(merged.DocumentElement, overlayRoot, _type);
            return merged;
        }

        /// <summary>
        /// Deserializes the first XML element matching <paramref name="elementName"/> from the given stream.
        /// When <paramref name="elementName"/> is null, accepts the type's canonical, CLR, and read-alias names.
        /// Use an explicit name when the element is stored under a member name that differs from the type
        /// (e.g. the <c>GameMetadata</c> type stored under a <c>Metadata</c> field).
        /// </summary>
        /// <typeparam name="T">The target type to deserialize.</typeparam>
        /// <param name="stream">The stream to read from.</param>
        /// <param name="elementName">Optional explicit XML name; omission accepts the declared type's read names.</param>
        /// <returns>The deserialized instance of <typeparamref name="T"/>.</returns>
        /// <exception cref="InvalidDataException">The requested element was not found.</exception>
        public T DeserializeNode<T>(Stream stream, string elementName = null)
        {
            using XmlReader reader = XmlReader.Create(stream, _settings.CreateReaderSettings());

            reader.MoveToContent();

            string name = elementName ?? typeof(T).Name;

            do
            {
                if (
                    reader.NodeType == XmlNodeType.Element
                    && (
                        elementName != null
                            ? reader.Name == name
                            : ReflectionHelper.MatchesPersistableName(typeof(T), reader.Name)
                    )
                )
                {
                    return (T)XmlDeserializer.ReadValue(typeof(T), reader, _settings);
                }
            } while (reader.Read());

            throw new InvalidDataException($"Element '{name}' not found.");
        }

        /// <summary>
        /// Deserializes one complete document from a caller-owned XML reader.
        /// </summary>
        /// <param name="reader">The XmlReader to use for deserialization.</param>
        /// <returns>The deserialized object.</returns>
        public object Deserialize(XmlReader reader)
        {
            reader.MoveToContent();
            object value = XmlDeserializer.ReadValue(_type, reader, _settings);
            reader.MoveToContent();
            return value;
        }

        /// <summary>
        /// Helper method to serialize an object to XML using an XmlWriter.
        /// </summary>
        /// <param name="writer">The XmlWriter to use for serialization.</param>
        /// <param name="obj">The object to serialize.</param>
        private void SerializeToXmlWriter(XmlWriter writer, object obj)
        {
            writer.WriteStartDocument();
            XmlSerializer.WriteValue(obj, writer, _settings, _settings.RootName);
            writer.WriteEndDocument();
        }

        /// <summary>
        /// Merges one overlay element into its matching target element.
        /// </summary>
        /// <param name="target">The target element to mutate.</param>
        /// <param name="overlay">The overlay element to apply.</param>
        /// <param name="type">The declared type represented by the elements, when known.</param>
        /// <param name="member">The containing member's polymorphic type declarations.</param>
        private static void MergeElement(
            XmlElement target,
            XmlElement overlay,
            Type type,
            MemberInfo member = null
        )
        {
            if (
                type != null
                && TypeHelper.HasAttribute<PersistableObjectAttribute>(type)
                && (type.IsAbstract || type.IsInterface)
            )
            {
                PersistableAttributes memberAttributes = new PersistableAttributes
                {
                    IncludeAttributes = member
                        ?.GetCustomAttributes<PersistableIncludeAttribute>()
                        .ToArray(),
                };
                Type overlayType = XmlDeserializer.ResolveActualType(
                    type,
                    overlay.Name,
                    memberAttributes
                );
                Type targetType = XmlDeserializer.ResolveActualType(
                    type,
                    target.Name,
                    memberAttributes
                );
                if (targetType != overlayType)
                {
                    target.ParentNode.ReplaceChild(
                        target.OwnerDocument.ImportNode(overlay, true),
                        target
                    );
                    return;
                }
                type = overlayType;
            }

            Dictionary<string, MemberInfo> members = new Dictionary<string, MemberInfo>();
            Dictionary<string, MemberInfo> attributes = new Dictionary<string, MemberInfo>();
            if (type != null && TypeHelper.HasAttribute<PersistableObjectAttribute>(type))
            {
                foreach (var entry in ReflectionHelper.GetElementMemberLookup(type))
                    members.Add(entry.Key, entry.Value);
                foreach (
                    var entry in ReflectionHelper.GetPersistableAttributeMap(
                        type,
                        ReflectionHelper.OperationType.Read
                    )
                )
                {
                    attributes.Add(entry.Key, entry.Value);
                    members.TryAdd(entry.Key, entry.Value);
                }
            }

            ValidateLayeredMembers(target, members, attributes);
            ValidateLayeredMembers(overlay, members, attributes);
            MergeAttributes(target, overlay, members, attributes);
            if (
                (!HasChildElements(target) && !HasChildElements(overlay))
                || (type != null && TypeHelper.IsEnumerable(type) && !TypeHelper.IsDictionary(type))
                || HasRepeatedChildNames(target)
                || HasRepeatedChildNames(overlay)
            )
            {
                ReplaceChildren(target, overlay);
                return;
            }

            foreach (XmlElement overlayChild in ChildElements(overlay))
            {
                members.TryGetValue(overlayChild.Name, out MemberInfo childMember);
                XmlElement targetChild = ChildElements(target)
                    .FirstOrDefault(child =>
                        child.Name == overlayChild.Name
                        || (
                            childMember != null
                            && members.GetValueOrDefault(child.Name) == childMember
                        )
                    );
                if (childMember != null)
                    foreach (
                        XmlAttribute attribute in target.Attributes.Cast<XmlAttribute>().ToArray()
                    )
                        if (attributes.GetValueOrDefault(attribute.Name) == childMember)
                            target.RemoveAttributeNode(attribute);

                if (targetChild == null)
                {
                    target.AppendChild(target.OwnerDocument.ImportNode(overlayChild, true));
                }
                else
                {
                    Type childType =
                        childMember != null ? ReflectionHelper.GetMemberType(childMember) : null;
                    MergeElement(targetChild, overlayChild, childType, childMember);
                }
            }
        }

        /// <summary>
        /// Applies overlay attributes, replacing any other accepted representation of each member.
        /// </summary>
        /// <param name="target">The target element to mutate.</param>
        /// <param name="overlay">The overlay element supplying the attributes.</param>
        /// <param name="members">The names accepted for members represented by the elements.</param>
        /// <param name="attributes">The names accepted as XML attributes.</param>
        private static void MergeAttributes(
            XmlElement target,
            XmlElement overlay,
            Dictionary<string, MemberInfo> members,
            Dictionary<string, MemberInfo> attributes
        )
        {
            foreach (XmlAttribute attribute in overlay.Attributes)
            {
                if (attributes.TryGetValue(attribute.Name, out MemberInfo member))
                {
                    foreach (
                        XmlAttribute existing in target.Attributes.Cast<XmlAttribute>().ToArray()
                    )
                        if (
                            existing.Name != attribute.Name
                            && attributes.GetValueOrDefault(existing.Name) == member
                        )
                            target.RemoveAttributeNode(existing);
                    foreach (XmlElement child in ChildElements(target).ToArray())
                        if (members.GetValueOrDefault(child.Name) == member)
                            target.RemoveChild(child);
                }
                target.SetAttribute(attribute.Name, attribute.Value);
            }
        }

        /// <summary>
        /// Rejects multiple names for an aliased member within an individual input layer.
        /// </summary>
        /// <param name="element">The defaults or overlay element to validate.</param>
        /// <param name="members">The accepted read names for its members.</param>
        /// <param name="attributes">The names accepted as XML attributes.</param>
        private static void ValidateLayeredMembers(
            XmlElement element,
            Dictionary<string, MemberInfo> members,
            Dictionary<string, MemberInfo> attributes
        )
        {
            HashSet<MemberInfo> supplied = new HashSet<MemberInfo>();
            foreach (
                MemberInfo member in element
                    .Attributes.Cast<XmlAttribute>()
                    .Select(attribute => attributes.GetValueOrDefault(attribute.Name))
                    .Concat(
                        ChildElements(element)
                            .Select(child => members.GetValueOrDefault(child.Name))
                    )
            )
                if (
                    member != null
                    && ReflectionHelper.HasReadAliases(member)
                    && !supplied.Add(member)
                )
                    throw new InvalidOperationException(
                        $"Member '{member.Name}' is provided more than once."
                    );
        }

        /// <summary>
        /// Replaces a target element's child nodes with an overlay element's child nodes.
        /// </summary>
        /// <param name="target">The target element to mutate.</param>
        /// <param name="overlay">The overlay element supplying the content.</param>
        private static void ReplaceChildren(XmlElement target, XmlElement overlay)
        {
            while (target.HasChildNodes)
                target.RemoveChild(target.FirstChild);
            foreach (XmlNode overlayChild in overlay.ChildNodes)
                target.AppendChild(target.OwnerDocument.ImportNode(overlayChild, true));
        }

        /// <summary>
        /// Determines whether an element repeats any child element name.
        /// </summary>
        /// <param name="element">The element to inspect.</param>
        /// <returns>True when any child element name occurs more than once.</returns>
        private static bool HasRepeatedChildNames(XmlElement element)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            foreach (XmlElement child in ChildElements(element))
            {
                if (!names.Add(child.Name))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether an element has any child elements.
        /// </summary>
        /// <param name="element">The element to inspect.</param>
        /// <returns>True when at least one child node is an element.</returns>
        private static bool HasChildElements(XmlElement element)
        {
            foreach (XmlNode child in element.ChildNodes)
            {
                if (child.NodeType == XmlNodeType.Element)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Enumerates the child elements of an element.
        /// </summary>
        /// <param name="element">The element to enumerate.</param>
        /// <returns>The element's child elements in document order.</returns>
        private static IEnumerable<XmlElement> ChildElements(XmlElement element)
        {
            foreach (XmlNode child in element.ChildNodes)
            {
                if (child is XmlElement childElement)
                    yield return childElement;
            }
        }
    }

    /// <summary>
    /// Provides methods for writing objects to XML.
    /// </summary>
    static class XmlSerializer
    {
        private static readonly ConcurrentDictionary<
            Type,
            PersistableWriteMetadata
        > _persistableWriteMetadataCache = new();
        private static readonly ConcurrentDictionary<(MemberInfo, Type), string> _elementNameCache =
            new();
        private static readonly ConcurrentDictionary<
            MemberInfo,
            PersistableAttributeAttribute
        > _attributeCache = new();
        private static readonly ConcurrentDictionary<
            MemberInfo,
            PersistableCollectionItemAttribute
        > _collectionCache = new();
        private static readonly ConcurrentDictionary<Type, bool> _persistableTypeCache = new();

        /// <summary>
        /// Writes an object to XML.
        /// </summary>
        /// <param name="obj">The object to write.</param>
        /// <param name="writer">The XmlWriter to use.</param>
        /// <param name="settings">The member-value policy for this write.</param>
        /// <param name="name">The optional name for the XML element.</param>
        public static void WriteValue(
            object obj,
            XmlWriter writer,
            GameSerializerSettings settings,
            string name = null
        )
        {
            if (obj == null)
            {
                return;
            }

            Type objType = obj.GetType();

            if (TypeHelper.IsScalar(objType))
            {
                WriteScalar(obj, writer, name);
            }
            else if (objType == typeof(Point))
            {
                WritePoint((Point)obj, writer, name);
            }
            else if (objType == typeof(Vector3))
            {
                Vector3 vector = (Vector3)obj;
                writer.WriteStartElement(name ?? nameof(Vector3));
                writer.WriteAttributeString(nameof(Vector3.X), XmlConvert.ToString(vector.X));
                writer.WriteAttributeString(nameof(Vector3.Y), XmlConvert.ToString(vector.Y));
                writer.WriteAttributeString(nameof(Vector3.Z), XmlConvert.ToString(vector.Z));
                writer.WriteEndElement();
            }
            else if (obj is IDictionary dictionary)
            {
                WriteDictionary(dictionary, writer, settings, name);
            }
            else if (obj is IEnumerable enumerable)
            {
                WriteCollection(enumerable, writer, settings, name);
            }
            else if (IsPersistableType(objType))
            {
                WritePersistable(obj, writer, settings, name);
            }
            else
            {
                throw new ArgumentException($"Object type {objType} not supported.");
            }
        }

        /// <summary>
        /// Returns whether a runtime type is persistable, reusing stable type metadata.
        /// </summary>
        /// <param name="type">The serialized runtime type.</param>
        /// <returns>Whether the type is persistable.</returns>
        private static bool IsPersistableType(Type type)
        {
            if (!_persistableTypeCache.TryGetValue(type, out bool result))
            {
                result = TypeHelper.HasAttribute<PersistableObjectAttribute>(type);
                _persistableTypeCache[type] = result;
            }
            return result;
        }

        /// <summary>
        /// Returns a member attribute, caching both configured and absent attributes.
        /// </summary>
        /// <typeparam name="T">The attribute type.</typeparam>
        /// <param name="member">The serialized member.</param>
        /// <param name="cache">The member attribute cache.</param>
        /// <returns>The configured attribute, or null.</returns>
        private static T GetCachedAttribute<T>(
            MemberInfo member,
            ConcurrentDictionary<MemberInfo, T> cache
        )
            where T : Attribute
        {
            if (!cache.TryGetValue(member, out T attribute))
            {
                attribute = (T)Attribute.GetCustomAttribute(member, typeof(T));
                cache[member] = attribute;
            }
            return attribute;
        }

        /// <summary>
        /// Writes a scalar value to XML.
        /// </summary>
        /// <param name="obj">The scalar object to write.</param>
        /// <param name="writer">The XmlWriter to use.</param>
        /// <param name="key">The optional key for the XML element.</param>
        private static void WriteScalar(object obj, XmlWriter writer, string key = null)
        {
            string value = TypeHelper.ConvertScalarToString(obj);
            if (key != null)
            {
                writer.WriteElementString(key, value);
            }
            else
            {
                writer.WriteString(value);
            }
        }

        /// <summary>
        /// Writes a point value to XML attributes.
        /// </summary>
        /// <param name="point">The point value to write.</param>
        /// <param name="writer">The XmlWriter to use.</param>
        /// <param name="key">The optional key for the XML element.</param>
        private static void WritePoint(Point point, XmlWriter writer, string key = null)
        {
            writer.WriteStartElement(key ?? nameof(Point));
            writer.WriteAttributeString(nameof(Point.X), point.X.ToString());
            writer.WriteAttributeString(nameof(Point.Y), point.Y.ToString());
            writer.WriteEndElement();
        }

        /// <summary>
        /// Writes a dictionary to XML.
        /// </summary>
        /// <param name="dictionary">The dictionary to write.</param>
        /// <param name="writer">The XmlWriter to use.</param>
        /// <param name="settings">The member-value policy for this write.</param>
        /// <param name="name">The optional name for the XML element.</param>
        private static void WriteDictionary(
            IDictionary dictionary,
            XmlWriter writer,
            GameSerializerSettings settings,
            string name = null
        )
        {
            string elementName = name;
            if (elementName == null)
            {
                Type elementType = dictionary.GetType().GetGenericArguments().FirstOrDefault();
                elementName = $"DictionaryOf{elementType.Name}";
            }

            writer.WriteStartElement(elementName);
            foreach (object key in dictionary.Keys)
            {
                writer.WriteStartElement("Entry");
                writer.WriteStartElement("Key");
                WriteValue(key, writer, settings);
                writer.WriteEndElement();
                writer.WriteStartElement("Value");
                WriteValue(dictionary[key], writer, settings);
                writer.WriteEndElement();
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        /// <summary>
        /// Writes a collection to XML.
        /// </summary>
        /// <param name="collection">The collection to write.</param>
        /// <param name="writer">The XmlWriter to use.</param>
        /// <param name="settings">The member-value policy for this write.</param>
        /// <param name="name">The optional name for the XML element.</param>
        /// <param name="itemName">The optional element name for each collection item.</param>
        private static void WriteCollection(
            IEnumerable collection,
            XmlWriter writer,
            GameSerializerSettings settings,
            string name = null,
            string itemName = null
        )
        {
            string elementName = name;
            if (elementName == null)
            {
                Type elementType =
                    collection.GetType().GetGenericArguments().FirstOrDefault()
                    ?? collection.GetType().GetElementType();
                elementName = $"ArrayOf{elementType.Name}";
            }

            writer.WriteStartElement(elementName);
            foreach (object item in collection)
            {
                WriteValue(
                    item,
                    writer,
                    settings,
                    itemName ?? ReflectionHelper.GetPersistableElementName(item.GetType())
                );
            }
            writer.WriteEndElement();
        }

        /// <summary>
        /// Writes a persistable object to XML.
        /// </summary>
        /// <param name="obj">The persistable object to write.</param>
        /// <param name="writer">The XmlWriter to use.</param>
        /// <param name="settings">The member-value policy for this write.</param>
        /// <param name="key">The optional key for the XML element.</param>
        private static void WritePersistable(
            object obj,
            XmlWriter writer,
            GameSerializerSettings settings,
            string key = null
        )
        {
            Type objType = obj.GetType();
            PersistableWriteMetadata metadata = GetPersistableWriteMetadata(objType);
            IReadOnlyList<MemberInfo> members = metadata.Members;
            IReadOnlyList<MemberInfo> attributes = metadata.Attributes;
            MemberInfo inlineCollectionMember = metadata.InlineCollectionMember;
            var record = obj as IXmlAttributeRecord;
            writer.WriteStartElement(record?.ElementName ?? key ?? objType.Name);
            if (record != null)
                foreach (var pair in record.Attributes)
                    writer.WriteAttributeString(
                        pair.Key,
                        pair.Value is bool flag
                            ? XmlConvert.ToString(flag)
                            : TypeHelper.ConvertScalarToString(pair.Value)
                    );

            for (int index = 0; index < attributes.Count; index++)
            {
                MemberInfo attribute = attributes[index];
                PersistableAttributeAttribute persistableAttr = GetCachedAttribute(
                    attribute,
                    _attributeCache
                );
                object attributeValue = settings.MemberValueProvider is { } attributeProvider
                    ? attributeProvider(attribute, obj)
                    : ReflectionHelper.GetMemberValue(attribute, obj);

                if (attributeValue != null)
                {
                    string stringValue = TypeHelper.ConvertScalarToString(attributeValue);
                    string attributeName = !string.IsNullOrEmpty(persistableAttr.Name)
                        ? persistableAttr.Name
                        : attribute.Name;
                    writer.WriteAttributeString(attributeName, stringValue);
                }
            }

            for (int index = 0; index < members.Count; index++)
            {
                MemberInfo member = members[index];
                object value = settings.MemberValueProvider is { } memberProvider
                    ? memberProvider(member, obj)
                    : ReflectionHelper.GetMemberValue(member, obj);
                bool isInlineCollection = member == inlineCollectionMember;

                if (isInlineCollection && value == null)
                    throw new InvalidOperationException(
                        $"Inline collection member '{objType.Name}.{member.Name}' cannot be null."
                    );

                if (value != null)
                {
                    if (isInlineCollection)
                    {
                        IEnumerable inlineCollection = (IEnumerable)value;
                        foreach (object item in inlineCollection)
                        {
                            if (item == null)
                                throw new InvalidOperationException(
                                    $"Inline collection member '{objType.Name}.{member.Name}' cannot contain null items."
                                );
                            WriteValue(
                                item,
                                writer,
                                settings,
                                ReflectionHelper.GetPersistableElementName(item.GetType())
                            );
                        }
                        continue;
                    }

                    string elementName = GetElementName(member, value);
                    PersistableCollectionItemAttribute collectionItem = GetCachedAttribute(
                        member,
                        _collectionCache
                    );
                    if (collectionItem != null && value is IEnumerable collection)
                    {
                        if (string.IsNullOrWhiteSpace(collectionItem.Name))
                            throw new InvalidOperationException(
                                $"Collection member '{member.Name}' requires an item element name."
                            );
                        WriteCollection(
                            collection,
                            writer,
                            settings,
                            elementName,
                            collectionItem.Name
                        );
                    }
                    else
                    {
                        WriteValue(value, writer, settings, elementName);
                    }
                }
            }
            writer.WriteEndElement();
        }

        /// <summary>
        /// Reuses successfully validated type metadata without retaining serialized object values.
        /// </summary>
        /// <param name="type">The runtime type whose ordered write metadata is required.</param>
        /// <returns>The type's existing member lists and validated inline collection member.</returns>
        private static PersistableWriteMetadata GetPersistableWriteMetadata(Type type)
        {
            if (
                !_persistableWriteMetadataCache.TryGetValue(
                    type,
                    out PersistableWriteMetadata metadata
                )
            )
            {
                metadata = new PersistableWriteMetadata(type);
                _persistableWriteMetadataCache[type] = metadata;
            }
            return metadata;
        }

        /// <summary>
        /// Determines the element name for a member based on its attributes and value type.
        /// </summary>
        /// <param name="member">The MemberInfo of the member.</param>
        /// <param name="value">The value of the member.</param>
        /// <returns>The determined element name.</returns>
        private static string GetElementName(MemberInfo member, object value)
        {
            (MemberInfo, Type) cacheKey = (member, value.GetType());
            if (!_elementNameCache.TryGetValue(cacheKey, out string name))
            {
                name = ResolveElementName(member, value);
                _elementNameCache[cacheKey] = name;
            }
            return name;
        }

        /// <summary>
        /// Resolves a member XML element name from its attributes and runtime value type.
        /// </summary>
        /// <param name="member">The serialized member.</param>
        /// <param name="value">The member value.</param>
        /// <returns>The configured XML element name.</returns>
        private static string ResolveElementName(MemberInfo member, object value)
        {
            Type valueType = value.GetType();
            PersistableIncludeAttribute[] includeAttributes = (PersistableIncludeAttribute[])
                Attribute.GetCustomAttributes(member, typeof(PersistableIncludeAttribute));

            foreach (PersistableIncludeAttribute includeAttr in includeAttributes)
            {
                if (includeAttr.PersistableType.IsAssignableFrom(valueType))
                {
                    return includeAttr.PersistableType.Name;
                }
            }

            PersistableMemberAttribute memberAttr = (PersistableMemberAttribute)
                Attribute.GetCustomAttribute(member, typeof(PersistableMemberAttribute));

            if (memberAttr != null)
            {
                if (!string.IsNullOrEmpty(memberAttr.Name))
                {
                    return memberAttr.Name;
                }
                if (memberAttr.UseTypeName)
                {
                    return valueType.Name;
                }
            }

            return member.Name;
        }

        /// <summary>
        /// Groups validated reflection metadata shared by every written instance of one type.
        /// </summary>
        private sealed class PersistableWriteMetadata
        {
            public IReadOnlyList<MemberInfo> Members { get; }
            public IReadOnlyList<MemberInfo> Attributes { get; }
            public MemberInfo InlineCollectionMember { get; }

            /// <summary>
            /// Resolves member lists and inline collection validation in their existing order.
            /// </summary>
            /// <param name="type">The runtime type being written.</param>
            public PersistableWriteMetadata(Type type)
            {
                Members = ReflectionHelper.GetPersistableMembers(
                    type,
                    ReflectionHelper.OperationType.Write
                );
                Attributes = ReflectionHelper.GetPersistableAttributes(
                    type,
                    ReflectionHelper.OperationType.Write
                );
                InlineCollectionMember = ReflectionHelper.GetInlineCollectionMember(
                    type,
                    ReflectionHelper.OperationType.Write
                );
            }
        }
    }

    /// <summary>
    /// Provides methods for reading objects from XML.
    /// </summary>
    static class XmlDeserializer
    {
        /// <summary>
        /// Reads scalar content unchanged and skips structural whitespace before complex values.
        /// </summary>
        /// <param name="objType">The type of object to read.</param>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="settings">The serializer settings that control deserialization.</param>
        /// <param name="attributes">Optional attributes for the object.</param>
        /// <returns>The read object.</returns>
        public static object ReadValue(
            Type objType,
            XmlReader reader,
            GameSerializerSettings settings,
            PersistableAttributes attributes = default
        )
        {
            if (TypeHelper.IsScalar(objType))
            {
                return ReadScalar(objType, reader);
            }
            objType = Nullable.GetUnderlyingType(objType) ?? objType;
            reader.MoveToContent();
            if (objType == typeof(Point))
            {
                return ReadPoint(reader);
            }
            if (objType == typeof(Vector3))
            {
                Vector3 vector = new(
                    XmlConvert.ToSingle(reader.GetAttribute(nameof(Vector3.X))),
                    XmlConvert.ToSingle(reader.GetAttribute(nameof(Vector3.Y))),
                    XmlConvert.ToSingle(reader.GetAttribute(nameof(Vector3.Z)))
                );
                reader.Skip();
                return vector;
            }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (TypeHelper.IsDictionary(objType))
                {
                    return ReadDictionary(objType, reader, settings);
                }
                else if (TypeHelper.IsEnumerable(objType))
                {
                    return ReadCollection(objType, reader, settings);
                }
                else if (
                    TypeHelper.HasAttribute<PersistableObjectAttribute>(objType)
                    || attributes.MemberAttribute?.UseTypeName == true
                )
                {
                    return ReadPersistable(objType, reader, settings, attributes);
                }
                else
                {
                    throw new ArgumentException($"Object type {objType.Name} not supported.");
                }
            }
            throw new ArgumentException(
                $"Invalid XML format. Expected Element or Text, got {reader.NodeType}."
            );
        }

        /// <summary>
        /// Reads a scalar value from XML.
        /// </summary>
        /// <param name="type">The type of scalar to read.</param>
        /// <param name="reader">The XmlReader to use.</param>
        /// <returns>The read scalar value.</returns>
        private static object ReadScalar(Type type, XmlReader reader)
        {
            string content;
            if (reader.NodeType == XmlNodeType.Element)
            {
                content = reader.ReadElementContentAsString();
            }
            else if (reader.NodeType == XmlNodeType.Attribute)
            {
                content = reader.Value;
            }
            else
            {
                content = reader.ReadContentAsString();
            }
            return TypeHelper.ConvertToScalar(content, type);
        }

        /// <summary>
        /// Reads a point value from XML attributes.
        /// </summary>
        /// <param name="reader">The XmlReader to use.</param>
        /// <returns>The read point value.</returns>
        private static Point ReadPoint(XmlReader reader)
        {
            int x = int.Parse(reader.GetAttribute(nameof(Point.X)));
            int y = int.Parse(reader.GetAttribute(nameof(Point.Y)));
            reader.Skip();
            return new Point(x, y);
        }

        /// <summary>
        /// Reads a dictionary from XML.
        /// </summary>
        /// <param name="type">The type of dictionary to read.</param>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="settings">The serializer settings that control deserialization.</param>
        /// <returns>The read dictionary.</returns>
        private static object ReadDictionary(
            Type type,
            XmlReader reader,
            GameSerializerSettings settings
        )
        {
            Type[] keyValueType = type.GetGenericArguments();
            Type keyType = keyValueType[0];
            Type valueType = keyValueType[1];

            // Sorted string keys must retain the same order across player locales.
            IDictionary dictionary =
                type == typeof(SortedDictionary<string, string>)
                    ? new SortedDictionary<string, string>(StringComparer.Ordinal)
                    : (IDictionary)Activator.CreateInstance(type);

            // Self-closing element (e.g. <Snapshots />), consume and return empty.
            if (reader.IsEmptyElement)
            {
                reader.Read();
                return dictionary;
            }

            int startDepth = reader.Depth;

            reader.ReadStartElement();
            while (reader.Depth > startDepth)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "Entry")
                {
                    reader.ReadStartElement("Entry");
                    reader.ReadStartElement("Key");
                    object objKey = ReadValue(keyType, reader, settings);
                    reader.ReadEndElement();
                    reader.ReadStartElement("Value");
                    object objValue = ReadValue(valueType, reader, settings);
                    reader.ReadEndElement();

                    dictionary.Add(objKey, objValue);
                }
                else if (!reader.Read())
                {
                    break;
                }
            }

            // Consume the dictionary's closing tag so ReadPersistable can continue reading sibling elements.
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                reader.ReadEndElement();
            }

            return dictionary;
        }

        /// <summary>
        /// Reads a collection from XML.
        /// </summary>
        /// <param name="type">The type of collection to read.</param>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="settings">The serializer settings that control deserialization.</param>
        /// <returns>The read collection.</returns>
        private static object ReadCollection(
            Type type,
            XmlReader reader,
            GameSerializerSettings settings
        )
        {
            Type elementType = GetCollectionElementType(type);
            if (elementType == null)
                throw new ArgumentException($"Collection type {type.Name} has no element type.");

            if (type.IsArray)
            {
                List<object> tempList = new List<object>();
                ReadCollectionElements(reader, elementType, tempList, settings);
                Array array = Array.CreateInstance(elementType, tempList.Count);
                for (int i = 0; i < tempList.Count; i++)
                {
                    array.SetValue(tempList[i], i);
                }
                return array;
            }
            else
            {
                object instance = Activator.CreateInstance(type);

                // Try IList first (List<T>, ArrayList, etc.)
                if (instance is IList list)
                {
                    ReadCollectionElements(reader, elementType, list, settings);
                    return list;
                }
                // Fall back to ICollection<T> for HashSet, SortedSet, etc.
                else
                {
                    // Use a temporary list, then copy to the collection.
                    List<object> tempList = new List<object>();
                    ReadCollectionElements(reader, elementType, tempList, settings);

                    // Use reflection to call Add method.
                    MethodInfo addMethod = type.GetMethod("Add");
                    foreach (object item in tempList)
                    {
                        addMethod.Invoke(instance, new[] { item });
                    }
                    return instance;
                }
            }
        }

        /// <summary>
        /// Gets the element type for a collection type.
        /// </summary>
        /// <param name="type">The collection type.</param>
        /// <returns>The collection element type, or null when it cannot be resolved.</returns>
        private static Type GetCollectionElementType(Type type)
        {
            if (type.IsArray)
                return type.GetElementType();

            Type elementType = type.GetGenericArguments().FirstOrDefault();
            if (elementType != null)
                return elementType;

            foreach (Type interfaceType in type.GetInterfaces())
            {
                if (
                    interfaceType.IsGenericType
                    && interfaceType.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                )
                    return interfaceType.GetGenericArguments()[0];
            }

            return null;
        }

        /// <summary>
        /// Reads collection elements from XML and adds them to the provided list.
        /// </summary>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="elementType">The type of elements in the collection.</param>
        /// <param name="collection">The collection to add elements to.</param>
        /// <param name="settings">The serializer settings that control deserialization.</param>
        private static void ReadCollectionElements(
            XmlReader reader,
            Type elementType,
            IList collection,
            GameSerializerSettings settings
        )
        {
            // Self-closing element (e.g. <UnrecruitedOfficers />), consume and return empty.
            if (reader.IsEmptyElement)
            {
                reader.Read();
                return;
            }

            int startDepth = reader.Depth;
            IDictionary<string, Type> persistableMap = ReflectionHelper.GetPersistableObjectMap();

            reader.ReadStartElement();
            while (reader.Depth > startDepth)
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    // A record owns its element names, including aliases shared with persistable types.
                    if (typeof(IXmlAttributeRecord).IsAssignableFrom(elementType))
                    {
                        collection.Add(ReadValue(elementType, reader, settings));
                        continue;
                    }

                    string elementName = reader.Name;
                    bool usesReadAlias = ReflectionHelper
                        .GetPersistableTypes(elementName)
                        .Any(type =>
                            ReflectionHelper
                                .GetReadAliases(type)
                                .Any(alias => alias.Name == elementName)
                        );
                    Type actualElementType = elementType;
                    if (usesReadAlias)
                    {
                        if (!TypeHelper.IsScalar(elementType))
                            actualElementType = ResolveActualType(
                                elementType,
                                elementName,
                                default
                            );
                    }
                    else if (persistableMap.TryGetValue(elementName, out Type mappedType))
                        actualElementType = mappedType;

                    object value = ReadValue(actualElementType, reader, settings);
                    collection.Add(value);
                }
                else if (!reader.Read())
                {
                    break;
                }
            }

            // Consume the collection's closing tag so ReadPersistable can continue reading sibling elements.
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                reader.ReadEndElement();
            }
        }

        /// <summary>
        /// Reads a persistable object from XML.
        /// </summary>
        /// <param name="objType">The type of persistable object to read.</param>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="settings">The serializer settings that control deserialization.</param>
        /// <param name="objAttributes">Optional attributes for the object.</param>
        /// <returns>The read persistable object.</returns>
        private static object ReadPersistable(
            Type objType,
            XmlReader reader,
            GameSerializerSettings settings,
            PersistableAttributes objAttributes = default
        )
        {
            string actualTypeName = reader.Name;
            Type actualType = objType;

            if (objType.IsInterface || objType.IsAbstract || objType == typeof(object))
            {
                actualType = ResolveActualType(objType, actualTypeName, objAttributes);
            }

            object obj = Activator.CreateInstance(actualType);
            if (obj is IXmlAttributeRecord record)
                record.ElementName = actualTypeName;

            IDictionary<string, MemberInfo> attributes =
                ReflectionHelper.GetPersistableAttributeMap(
                    actualType,
                    ReflectionHelper.OperationType.Read
                );

            IDictionary<string, MemberInfo> memberLookup = ReflectionHelper.GetElementMemberLookup(
                actualType
            );
            MemberInfo inlineCollectionMember = ReflectionHelper.GetInlineCollectionMember(
                actualType,
                ReflectionHelper.OperationType.Read
            );
            Type inlineElementType =
                inlineCollectionMember == null
                    ? null
                    : GetCollectionElementType(
                        ReflectionHelper.GetMemberType(inlineCollectionMember)
                    );
            IList inlineCollection =
                inlineCollectionMember == null
                    ? null
                    : ReflectionHelper.GetMemberValue(inlineCollectionMember, obj) as IList;
            if (inlineCollectionMember != null && inlineCollection == null)
                throw new InvalidOperationException(
                    $"Inline collection member '{actualType.Name}.{inlineCollectionMember.Name}' must be initialized before deserialization."
                );

            HashSet<MemberInfo> populatedAttributes = reader.HasAttributes
                ? ReadAttributes(reader, attributes, obj)
                : new HashSet<MemberInfo>();

            HashSet<MemberInfo> populatedAliasedMembers = new HashSet<MemberInfo>(
                populatedAttributes
            );

            if (reader.IsEmptyElement)
            {
                reader.Read();
                return obj;
            }

            reader.ReadStartElement();

            while (reader.NodeType != XmlNodeType.EndElement)
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    string elementName = reader.Name;
                    memberLookup.TryGetValue(elementName, out MemberInfo member);

                    if (inlineCollectionMember != null && member == inlineCollectionMember)
                    {
                        string message =
                            $"Unknown element '{elementName}' encountered while deserializing {actualType.Name}.";
                        if (!settings.IgnoreUnknownElements)
                            throw new InvalidOperationException(message);

                        settings.UnknownElementSkipped?.Invoke(actualType, elementName);
                        reader.Skip();
                        continue;
                    }

                    if (member != null)
                    {
                        if (populatedAttributes.Contains(member))
                            throw new InvalidOperationException(
                                $"Member '{elementName}' cannot be provided as both an attribute and an element."
                            );
                        if (
                            ReflectionHelper.HasReadAliases(member)
                            && !populatedAliasedMembers.Add(member)
                        )
                            throw new InvalidOperationException(
                                $"Member '{member.Name}' is provided more than once."
                            );
                        object value = ReadMember(member, reader, settings);
                        ReflectionHelper.SetMemberValue(member, obj, value);
                    }
                    else if (attributes.TryGetValue(elementName, out MemberInfo attributeMember))
                    {
                        if (populatedAttributes.Contains(attributeMember))
                            throw new InvalidOperationException(
                                $"Member '{elementName}' cannot be provided as both an attribute and an element."
                            );
                        if (
                            ReflectionHelper.HasReadAliases(attributeMember)
                            && !populatedAliasedMembers.Add(attributeMember)
                        )
                            throw new InvalidOperationException(
                                $"Member '{attributeMember.Name}' is provided more than once."
                            );
                        object value = ReadMember(attributeMember, reader, settings);
                        ReflectionHelper.SetMemberValue(attributeMember, obj, value);
                    }
                    else if (inlineCollectionMember != null)
                    {
                        PersistableAttributes inlineElementAttributes = new PersistableAttributes
                        {
                            IncludeAttributes = (PersistableIncludeAttribute[])
                                Attribute.GetCustomAttributes(
                                    inlineCollectionMember,
                                    typeof(PersistableIncludeAttribute)
                                ),
                        };
                        if (
                            settings.IgnoreUnknownElements
                            && !CanResolveActualType(
                                inlineElementType,
                                elementName,
                                inlineElementAttributes
                            )
                        )
                        {
                            settings.UnknownElementSkipped?.Invoke(actualType, elementName);
                            reader.Skip();
                            continue;
                        }

                        object item = ReadValue(inlineElementType, reader, settings);
                        inlineCollection.Add(item);
                    }
                    else
                    {
                        string message =
                            $"Unknown element '{elementName}' encountered while deserializing {actualType.Name}.";
                        if (!settings.IgnoreUnknownElements)
                            throw new InvalidOperationException(message);

                        settings.UnknownElementSkipped?.Invoke(actualType, elementName);
                        reader.Skip();
                    }
                }
                else
                {
                    reader.Read();
                }
            }
            reader.ReadEndElement();
            return obj;
        }

        /// <summary>
        /// Resolves the actual type for abstract or interface types.
        /// </summary>
        /// <param name="objType">The declared object type.</param>
        /// <param name="actualTypeName">The name of the actual type from XML.</param>
        /// <param name="objAttributes">The persistable attributes.</param>
        /// <returns>The resolved actual type.</returns>
        internal static Type ResolveActualType(
            Type objType,
            string actualTypeName,
            PersistableAttributes objAttributes
        )
        {
            Type[] includedTypes =
                objAttributes
                    .IncludeAttributes?.Select(attribute => attribute.PersistableType)
                    .Where(type => ReflectionHelper.MatchesPersistableName(type, actualTypeName))
                    .Distinct()
                    .ToArray()
                ?? Array.Empty<Type>();
            if (
                includedTypes.Length > 1
                && includedTypes.Any(type =>
                    ReflectionHelper.GetReadAliases(type).Any(alias => alias.Name == actualTypeName)
                )
            )
                throw new InvalidOperationException(
                    $"XML element '{actualTypeName}' is ambiguous for '{objType.Name}'."
                );
            if (includedTypes.Length > 0)
                return includedTypes[0];

            Type[] candidates = ReflectionHelper
                .GetPersistableTypes(actualTypeName)
                .Where(objType.IsAssignableFrom)
                .ToArray();
            if (candidates.Length > 1)
                throw new InvalidOperationException(
                    $"XML element '{actualTypeName}' is ambiguous for '{objType.Name}'."
                );
            Type resolvedType = candidates.SingleOrDefault();
            if (resolvedType == null)
            {
                throw new InvalidOperationException(
                    $"Could not find a valid type to instantiate for {objType.Name}. XML element: {actualTypeName}"
                );
            }

            return resolvedType;
        }

        /// <summary>
        /// Returns whether an XML element identifies a concrete type assignable to the declared type.
        /// </summary>
        /// <param name="objType">The declared object type.</param>
        /// <param name="actualTypeName">The XML element name.</param>
        /// <param name="objAttributes">The persistable attributes.</param>
        /// <returns>True when the element identifies a compatible concrete type.</returns>
        private static bool CanResolveActualType(
            Type objType,
            string actualTypeName,
            PersistableAttributes objAttributes
        )
        {
            if (!objType.IsInterface && !objType.IsAbstract)
                return true;

            if (
                objAttributes.IncludeAttributes?.Any(includeAttribute =>
                    ReflectionHelper.MatchesPersistableName(
                        includeAttribute.PersistableType,
                        actualTypeName
                    )
                ) == true
            )
            {
                return true;
            }

            return ReflectionHelper
                .GetPersistableTypes(actualTypeName)
                .Any(objType.IsAssignableFrom);
        }

        /// <summary>
        /// Reads attributes from XML and sets them on the object.
        /// </summary>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="attributes">The dictionary of persistable attributes.</param>
        /// <param name="obj">The object to set attributes on.</param>
        /// <returns>The read attributes.</returns>
        private static HashSet<MemberInfo> ReadAttributes(
            XmlReader reader,
            IDictionary<string, MemberInfo> attributes,
            object obj
        )
        {
            HashSet<MemberInfo> populated = new HashSet<MemberInfo>();
            for (int i = 0; i < reader.AttributeCount; i++)
            {
                reader.MoveToAttribute(i);
                if (attributes.TryGetValue(reader.Name, out MemberInfo attribute))
                {
                    if (!populated.Add(attribute) && ReflectionHelper.HasReadAliases(attribute))
                        throw new InvalidOperationException(
                            $"Member '{attribute.Name}' is provided more than once."
                        );
                    Type attributeType = ReflectionHelper.GetMemberType(attribute);
                    object value = TypeHelper.ConvertToScalar(reader.Value, attributeType);
                    ReflectionHelper.SetMemberValue(attribute, obj, value);
                }
                else if (obj is IXmlAttributeRecord record && reader.NamespaceURI.Length == 0)
                    record.ReadAttribute(reader.Name, reader.Value);
            }
            reader.MoveToElement();
            return populated;
        }

        /// <summary>
        /// Reads a member of a persistable object from XML.
        /// </summary>
        /// <param name="info">The MemberInfo of the member to read.</param>
        /// <param name="reader">The XmlReader to use.</param>
        /// <param name="settings">The serializer settings that control deserialization.</param>
        /// <returns>The read member value.</returns>
        private static object ReadMember(
            MemberInfo info,
            XmlReader reader,
            GameSerializerSettings settings
        )
        {
            Type type = ReflectionHelper.GetMemberType(info);

            // Validate scalar types.
            if (TypeHelper.IsScalar(type) && reader.HasAttributes)
            {
                throw new InvalidOperationException(
                    $"Element '{reader.Name}' cannot have attributes when deserializing scalar type '{type.Name}'."
                );
            }

            // Validate persistable objects.
            if (
                TypeHelper.HasAttribute<PersistableObjectAttribute>(type)
                && reader.NodeType != XmlNodeType.Element
            )
            {
                throw new InvalidOperationException(
                    $"Element '{reader.Name}' must be an XML element when deserializing object type '{type.Name}'."
                );
            }

            if (reader.IsEmptyElement && TypeHelper.IsScalar(type))
            {
                reader.Read();
                return null;
            }

            PersistableAttributes attributes = new PersistableAttributes
            {
                IncludeAttributes = (PersistableIncludeAttribute[])
                    Attribute.GetCustomAttributes(info, typeof(PersistableIncludeAttribute)),
                MemberAttribute = (PersistableMemberAttribute)
                    Attribute.GetCustomAttribute(info, typeof(PersistableMemberAttribute)),
                AttributeAttributes = (PersistableAttributeAttribute[])
                    Attribute.GetCustomAttributes(info, typeof(PersistableAttributeAttribute)),
            };

            return ReadValue(type, reader, settings, attributes);
        }
    }

    /// <summary>
    /// Provides helper methods for reflection-related operations.
    /// </summary>
    static class ReflectionHelper
    {
        private const BindingFlags _commonBindingFlags =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.Static;

        private static readonly ConcurrentDictionary<
            MemberInfo,
            IReadOnlyList<PersistableReadAliasAttribute>
        > _readAliasCache = new();
        private static readonly ConcurrentDictionary<MemberInfo, bool> _aliasedMemberCache = new();
        private static readonly ConcurrentDictionary<Type, string> _typeNameCache = new();
        private static IDictionary<string, Type> _persistableObjectMap;
        private static IDictionary<string, IReadOnlyList<Type>> _persistableTypesByName;

        // Reflection metadata is expensive to compute and stable per type, so it is memoized.
        private static readonly ConcurrentDictionary<
            (Type, OperationType),
            IReadOnlyList<MemberInfo>
        > _persistableMembersCache = new();

        private static readonly ConcurrentDictionary<
            (Type, OperationType),
            IReadOnlyList<MemberInfo>
        > _persistableAttributesCache = new();

        private static readonly ConcurrentDictionary<
            (Type, OperationType),
            MemberInfo
        > _inlineCollectionMemberCache = new();

        private static readonly ConcurrentDictionary<
            (Type, OperationType),
            IDictionary<string, MemberInfo>
        > _persistableAttributeMapCache = new();

        private static readonly ConcurrentDictionary<
            Type,
            IDictionary<string, MemberInfo>
        > _elementMemberLookupCache = new();

        public enum OperationType
        {
            Write,
            Read,
        };

        /// <summary>
        /// Gets all persistable members of a given type.
        /// </summary>
        /// <param name="classType">The type to get members from.</param>
        /// <param name="operationType">The type of operation to get members for.</param>
        /// <returns>An enumerable of persistable MemberInfo objects.</returns>
        public static IReadOnlyList<MemberInfo> GetPersistableMembers(
            Type classType,
            OperationType operationType
        )
        {
            (Type, OperationType) cacheKey = (classType, operationType);
            if (
                _persistableMembersCache.TryGetValue(cacheKey, out IReadOnlyList<MemberInfo> cached)
            )
            {
                return cached;
            }

            bool IsPersistable(MemberInfo member)
            {
                bool isInstanceField = member is FieldInfo field && !field.IsStatic;
                bool isInstanceProperty =
                    member is PropertyInfo property
                    && property.GetMethod?.IsStatic != true
                    && property.SetMethod?.IsStatic != true;
                bool isPublicField = member is FieldInfo publicField && publicField.IsPublic;
                bool isPublicProperty =
                    member is PropertyInfo publicProperty
                    && publicProperty.GetMethod?.IsPublic == true;
                bool hasPersistableAttribute = member.IsDefined(
                    typeof(PersistableMemberAttribute),
                    true
                );
                var ignore = member.GetCustomAttribute<PersistableIgnoreAttribute>();
                bool isIgnored =
                    ignore != null && (operationType == OperationType.Write || ignore.OnRead);
                bool hasAlternativePersistableAttribute = member.IsDefined(
                    typeof(PersistableAttributeAttribute),
                    true
                );

                return (isInstanceField || isInstanceProperty)
                    && (isPublicField || isPublicProperty || hasPersistableAttribute)
                    && !isIgnored
                    && !hasAlternativePersistableAttribute;
            }

            IEnumerable<FieldInfo> GetFieldsIncludingPrivateBaseFields()
            {
                foreach (FieldInfo field in classType.GetFields(_commonBindingFlags))
                {
                    yield return field;
                }

                for (
                    Type currentType = classType.BaseType;
                    currentType != null;
                    currentType = currentType.BaseType
                )
                {
                    foreach (
                        FieldInfo field in currentType
                            .GetFields(_commonBindingFlags | BindingFlags.DeclaredOnly)
                            .Where(field => field.IsPrivate)
                    )
                    {
                        yield return field;
                    }
                }
            }

            IEnumerable<MemberInfo> fields = GetFieldsIncludingPrivateBaseFields()
                .Where(IsPersistable)
                .Cast<MemberInfo>();

            IEnumerable<MemberInfo> properties = classType
                .GetProperties(_commonBindingFlags)
                .Where(property => property.CanRead && property.CanWrite)
                .Where(IsPersistable)
                .Cast<MemberInfo>();

            IReadOnlyList<MemberInfo> members = fields.Concat(properties).ToList();
            _persistableMembersCache[cacheKey] = members;
            return members;
        }

        /// <summary>
        /// Returns and validates the single inline collection declared by a persistable type,
        /// reusing immutable metadata for each type and operation.
        /// </summary>
        /// <param name="classType">The type declaring the inline collection.</param>
        /// <param name="operationType">The serialization operation being performed.</param>
        /// <returns>The inline collection member, or null when none is declared.</returns>
        public static MemberInfo GetInlineCollectionMember(
            Type classType,
            OperationType operationType
        )
        {
            (Type, OperationType) cacheKey = (classType, operationType);
            if (_inlineCollectionMemberCache.TryGetValue(cacheKey, out MemberInfo cached))
                return cached;

            MemberInfo[] members = GetPersistableMembers(classType, operationType)
                .Where(member =>
                    Attribute.IsDefined(member, typeof(PersistableInlineCollectionAttribute))
                )
                .ToArray();
            if (members.Length > 1)
                throw new InvalidOperationException(
                    $"Persistable type '{classType.Name}' declares more than one inline collection."
                );

            MemberInfo member = members.SingleOrDefault();
            if (member != null)
                ValidateInlineCollectionMember(classType, member);
            _inlineCollectionMemberCache[cacheKey] = member;
            return member;
        }

        /// <summary>
        /// Verifies that an inline collection can be populated by the deserializer.
        /// </summary>
        /// <param name="classType">The type declaring the member.</param>
        /// <param name="member">The member marked as an inline collection.</param>
        public static void ValidateInlineCollectionMember(Type classType, MemberInfo member)
        {
            Type memberType = GetMemberType(member);
            if (
                memberType.IsArray
                || !typeof(IList).IsAssignableFrom(memberType)
                || GetInlineCollectionElementType(memberType) == null
            )
            {
                throw new InvalidOperationException(
                    $"Inline collection member '{classType.Name}.{member.Name}' must be a mutable generic IList."
                );
            }
        }

        /// <summary>
        /// Returns the element type exposed by a generic collection type.
        /// </summary>
        /// <param name="collectionType">The collection type to inspect.</param>
        /// <returns>The collection element type, or null when it cannot be resolved.</returns>
        private static Type GetInlineCollectionElementType(Type collectionType)
        {
            Type elementType = collectionType.GetGenericArguments().FirstOrDefault();
            if (elementType != null)
                return elementType;

            Type enumerableType = collectionType
                .GetInterfaces()
                .FirstOrDefault(interfaceType =>
                    interfaceType.IsGenericType
                    && interfaceType.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                );
            return enumerableType?.GetGenericArguments()[0];
        }

        /// <summary>
        /// Gets all persistable attributes of a given type.
        /// </summary>
        /// <param name="classType">The type to get attributes from.</param>
        /// <param name="operationType">The type of operation to get attributes for.</param>
        /// <returns>An enumerable of MemberInfo objects representing persistable attributes.</returns>
        public static IReadOnlyList<MemberInfo> GetPersistableAttributes(
            Type classType,
            OperationType operationType
        )
        {
            (Type, OperationType) cacheKey = (classType, operationType);
            if (
                _persistableAttributesCache.TryGetValue(
                    cacheKey,
                    out IReadOnlyList<MemberInfo> cached
                )
            )
            {
                return cached;
            }

            bool IsPersistableAttribute(MemberInfo member)
            {
                bool isInstanceField = member is FieldInfo field && !field.IsStatic;
                bool isInstanceProperty =
                    member is PropertyInfo property
                    && property.GetMethod?.IsStatic != true
                    && property.SetMethod?.IsStatic != true;
                bool hasPersistableAttribute = member.IsDefined(
                    typeof(PersistableAttributeAttribute),
                    true
                );
                var ignore = member.GetCustomAttribute<PersistableIgnoreAttribute>();
                bool isIgnored =
                    ignore != null && (operationType == OperationType.Write || ignore.OnRead);

                return (isInstanceField || isInstanceProperty)
                    && hasPersistableAttribute
                    && !isIgnored;
            }

            IEnumerable<MemberInfo> fields = classType
                .GetFields(_commonBindingFlags)
                .Where(IsPersistableAttribute)
                .Cast<MemberInfo>();

            IEnumerable<MemberInfo> properties = classType
                .GetProperties(_commonBindingFlags)
                .Where(property => property.CanRead && property.CanWrite)
                .Where(IsPersistableAttribute)
                .Cast<MemberInfo>();

            IReadOnlyList<MemberInfo> attributes = fields.Concat(properties).ToList();
            _persistableAttributesCache[cacheKey] = attributes;
            return attributes;
        }

        /// <summary>
        /// Gets a dictionary mapping attribute names to their MemberInfo for all persistable attributes of a type.
        /// </summary>
        /// <param name="classType">The type to get the attribute map for.</param>
        /// <param name="operationType">The type of operation to get attributes for.</param>
        /// <returns>A dictionary mapping attribute names to MemberInfo objects.</returns>
        public static IDictionary<string, MemberInfo> GetPersistableAttributeMap(
            Type classType,
            OperationType operationType
        )
        {
            (Type, OperationType) cacheKey = (classType, operationType);
            if (
                _persistableAttributeMapCache.TryGetValue(
                    cacheKey,
                    out IDictionary<string, MemberInfo> cached
                )
            )
            {
                return cached;
            }

            Dictionary<string, MemberInfo> attributeMap = new Dictionary<string, MemberInfo>();
            List<MemberInfo> attributeMembers = new List<MemberInfo>();
            HashSet<(Module, int)> declarations = new HashSet<(Module, int)>();
            Type currentType = classType;

            while (currentType != null)
            {
                foreach (MemberInfo member in GetPersistableAttributes(currentType, operationType))
                {
                    if (!declarations.Add((member.Module, member.MetadataToken)))
                        continue;
                    attributeMembers.Add(member);
                    PersistableAttributeAttribute attr = (PersistableAttributeAttribute)
                        Attribute.GetCustomAttribute(member, typeof(PersistableAttributeAttribute));
                    string key = attr?.Name ?? member.Name;

                    if (!attributeMap.ContainsKey(key))
                    {
                        attributeMap[key] = member;
                    }
                }

                currentType = currentType.BaseType;
            }

            if (operationType == OperationType.Read)
                foreach (MemberInfo member in attributeMembers)
                    AddReadAliases(attributeMap, member, GetReadAliases(member));

            _persistableAttributeMapCache[cacheKey] = attributeMap;
            return attributeMap;
        }

        /// <summary>
        /// Gets a dictionary mapping XML element names to the members they deserialize into,
        /// replicating the resolution order of the former per-element linear search.
        /// </summary>
        /// <param name="classType">The type whose element-to-member lookup should be built.</param>
        /// <returns>A cached dictionary mapping element names to MemberInfo objects.</returns>
        public static IDictionary<string, MemberInfo> GetElementMemberLookup(Type classType)
        {
            if (
                _elementMemberLookupCache.TryGetValue(
                    classType,
                    out IDictionary<string, MemberInfo> cached
                )
            )
            {
                return cached;
            }

            Dictionary<string, MemberInfo> lookup = new Dictionary<string, MemberInfo>();

            // Members are processed in order and the first to claim a name keeps it, matching
            // the first-match-wins behavior of the previous linear search.
            foreach (MemberInfo member in GetPersistableMembers(classType, OperationType.Read))
            {
                PersistableIncludeAttribute[] includeAttributes = (PersistableIncludeAttribute[])
                    Attribute.GetCustomAttributes(member, typeof(PersistableIncludeAttribute));
                foreach (PersistableIncludeAttribute includeAttribute in includeAttributes)
                {
                    AddElementName(lookup, includeAttribute.PersistableType.Name, member);
                }

                PersistableMemberAttribute memberAttribute = (PersistableMemberAttribute)
                    Attribute.GetCustomAttribute(member, typeof(PersistableMemberAttribute));
                if (memberAttribute != null)
                {
                    if (!string.IsNullOrEmpty(memberAttribute.Name))
                    {
                        AddElementName(lookup, memberAttribute.Name, member);
                    }
                    if (memberAttribute.UseTypeName)
                    {
                        Type memberType = GetMemberType(member);
                        AddElementName(lookup, memberType.Name, member);
                        if (
                            memberType.IsInterface
                            || memberType.IsAbstract
                            || memberType == typeof(object)
                        )
                        {
                            foreach (Type candidate in GetPersistableObjectMap().Values.Distinct())
                            {
                                if (memberType.IsAssignableFrom(candidate))
                                    AddElementName(lookup, candidate.Name, member);
                            }
                        }
                    }
                }

                AddElementName(lookup, member.Name, member);
            }

            IDictionary<string, MemberInfo> attributes = GetPersistableAttributeMap(
                classType,
                OperationType.Read
            );
            foreach (MemberInfo member in GetPersistableMembers(classType, OperationType.Read))
            {
                ValidateReadAliases(attributes, member, GetReadAliases(member));
                AddReadAliases(lookup, member, GetReadAliases(member));
                foreach (
                    PersistableIncludeAttribute include in member.GetCustomAttributes<PersistableIncludeAttribute>()
                )
                {
                    ValidateReadAliases(
                        attributes,
                        member,
                        GetReadAliases(include.PersistableType)
                    );
                    AddReadAliases(lookup, member, GetReadAliases(include.PersistableType));
                }
            }
            foreach (MemberInfo member in attributes.Values.Distinct())
                ValidateReadAliases(lookup, member, GetReadAliases(member));

            _elementMemberLookupCache[classType] = lookup;
            return lookup;
        }

        /// <summary>
        /// Returns the additional names accepted when reading one declared type or member.
        /// </summary>
        /// <param name="member">The type or member declaring read aliases.</param>
        /// <returns>The declared aliases without inherited type aliases.</returns>
        public static IReadOnlyList<PersistableReadAliasAttribute> GetReadAliases(
            MemberInfo member
        ) =>
            _readAliasCache.GetOrAdd(
                member,
                item =>
                    item.GetCustomAttributes<PersistableReadAliasAttribute>(inherit: false)
                        .ToArray()
            );

        /// <summary>
        /// Checks whether a member accepts aliases directly or through explicitly included types.
        /// </summary>
        /// <param name="member">The persisted member being read.</param>
        /// <returns>True when additional read names identify the member.</returns>
        public static bool HasReadAliases(MemberInfo member) =>
            _aliasedMemberCache.GetOrAdd(
                member,
                item =>
                    GetReadAliases(item).Count > 0
                    || item.GetCustomAttributes<PersistableIncludeAttribute>()
                        .Any(include => GetReadAliases(include.PersistableType).Count > 0)
            );

        /// <summary>
        /// Checks the canonical, CLR, and additional read names of a persistable type.
        /// </summary>
        /// <param name="type">The type being resolved.</param>
        /// <param name="name">The XML name supplied by the document.</param>
        /// <returns>True when the name identifies the type.</returns>
        public static bool MatchesPersistableName(Type type, string name) =>
            type.Name == name
            || GetPersistableElementName(type) == name
            || GetReadAliases(type).Any(alias => alias.Name == name);

        /// <summary>
        /// Adds read aliases while rejecting names already assigned to another member.
        /// </summary>
        /// <param name="lookup">The completed canonical name lookup.</param>
        /// <param name="member">The member the aliases identify.</param>
        /// <param name="aliases">The additional XML names to register.</param>
        private static void AddReadAliases(
            IDictionary<string, MemberInfo> lookup,
            MemberInfo member,
            IEnumerable<PersistableReadAliasAttribute> aliases
        )
        {
            ValidateReadAliases(lookup, member, aliases);
            foreach (PersistableReadAliasAttribute alias in aliases)
                lookup[alias.Name] = member;
        }

        /// <summary>
        /// Rejects aliases that identify a different member in a read-name lookup.
        /// </summary>
        /// <param name="lookup">The accepted names to check for conflicts.</param>
        /// <param name="member">The member declaring the aliases.</param>
        /// <param name="aliases">The additional XML names to validate.</param>
        private static void ValidateReadAliases(
            IDictionary<string, MemberInfo> lookup,
            MemberInfo member,
            IEnumerable<PersistableReadAliasAttribute> aliases
        )
        {
            foreach (PersistableReadAliasAttribute alias in aliases)
            {
                if (
                    lookup.TryGetValue(alias.Name, out MemberInfo existing)
                    && !existing.Equals(member)
                )
                    throw new InvalidOperationException(
                        $"Read alias '{alias.Name}' on '{member.DeclaringType.Name}.{member.Name}' conflicts with '{existing.DeclaringType.Name}.{existing.Name}'."
                    );
            }
        }

        /// <summary>
        /// Adds an element name to the lookup when it is populated and not already claimed.
        /// </summary>
        /// <param name="lookup">The element-to-member lookup being built.</param>
        /// <param name="name">The element name that resolves to the member.</param>
        /// <param name="member">The member resolved by the name.</param>
        private static void AddElementName(
            IDictionary<string, MemberInfo> lookup,
            string name,
            MemberInfo member
        )
        {
            if (!string.IsNullOrEmpty(name) && !lookup.ContainsKey(name))
            {
                lookup[name] = member;
            }
        }

        /// <summary>
        /// Gets a dictionary mapping type names to Type objects for all persistable types in the current AppDomain.
        /// </summary>
        /// <returns>A dictionary mapping type names to Type objects.</returns>
        public static IDictionary<string, Type> GetPersistableObjectMap()
        {
            if (_persistableObjectMap != null)
                return _persistableObjectMap;

            Dictionary<string, Type> persistableMap = new Dictionary<string, Type>();
            foreach (KeyValuePair<string, IReadOnlyList<Type>> entry in GetPersistableTypeMap())
            {
                foreach (Type type in entry.Value)
                    AddPersistableTypeName(persistableMap, entry.Key, type);
            }

            _persistableObjectMap = persistableMap;
            return _persistableObjectMap;
        }

        /// <summary>
        /// Gets the concrete persistable types registered for an XML element name.
        /// </summary>
        /// <param name="elementName">The XML element name used to resolve the types.</param>
        /// <returns>The matching concrete types.</returns>
        public static IReadOnlyList<Type> GetPersistableTypes(string elementName)
        {
            return GetPersistableTypeMap().TryGetValue(elementName, out IReadOnlyList<Type> types)
                ? types
                : Array.Empty<Type>();
        }

        /// <summary>
        /// Gets the cached index of concrete persistable types by XML element name.
        /// </summary>
        /// <returns>The persistable type index.</returns>
        private static IDictionary<string, IReadOnlyList<Type>> GetPersistableTypeMap()
        {
            if (_persistableTypesByName != null)
                return _persistableTypesByName;

            Dictionary<string, List<Type>> typesByName = new Dictionary<string, List<Type>>();
            foreach (
                Type type in AppDomain
                    .CurrentDomain.GetAssemblies()
                    .SelectMany(assembly =>
                    {
                        try
                        {
                            return assembly.GetTypes();
                        }
                        catch (ReflectionTypeLoadException exception)
                        {
                            return exception.Types.Where(candidate => candidate != null);
                        }
                    })
                    .Where(type =>
                        Attribute.IsDefined(type, typeof(PersistableObjectAttribute))
                        && !type.IsAbstract
                        && !type.IsInterface
                    )
            )
            {
                AddPersistableType(typesByName, GetPersistableElementName(type), type);
                AddPersistableType(typesByName, type.Name, type);
                foreach (PersistableReadAliasAttribute alias in GetReadAliases(type))
                    AddPersistableType(typesByName, alias.Name, type);
            }

            _persistableTypesByName = typesByName.ToDictionary(
                entry => entry.Key,
                entry => (IReadOnlyList<Type>)entry.Value.ToArray()
            );
            return _persistableTypesByName;
        }

        /// <summary>
        /// Adds a concrete persistable type to a named lookup without duplicating aliases.
        /// </summary>
        /// <param name="typesByName">The lookup receiving the type.</param>
        /// <param name="name">The XML element name that resolves the type.</param>
        /// <param name="type">The concrete persistable type.</param>
        private static void AddPersistableType(
            IDictionary<string, List<Type>> typesByName,
            string name,
            Type type
        )
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (!typesByName.TryGetValue(name, out List<Type> types))
            {
                types = new List<Type>();
                typesByName[name] = types;
            }

            if (!types.Contains(type))
                types.Add(type);
        }

        /// <summary>
        /// Returns the XML element name used for a persistable object type.
        /// </summary>
        /// <param name="type">The type whose element name should be returned.</param>
        /// <returns>The configured persistable name, or the type name when none is configured.</returns>
        public static string GetPersistableElementName(Type type)
        {
            if (_typeNameCache.TryGetValue(type, out string cachedName))
                return cachedName;
            PersistableObjectAttribute attr = (PersistableObjectAttribute)
                Attribute.GetCustomAttribute(type, typeof(PersistableObjectAttribute), false);

            string name = string.IsNullOrWhiteSpace(attr?.Name) ? type.Name : attr.Name;
            _typeNameCache[type] = name;
            return name;
        }

        /// <summary>
        /// Adds a persistable type name mapping when the name is populated and unused.
        /// </summary>
        /// <param name="persistableMap">The map receiving the type name.</param>
        /// <param name="name">The name that can resolve the type.</param>
        /// <param name="type">The type resolved by the name.</param>
        private static void AddPersistableTypeName(
            IDictionary<string, Type> persistableMap,
            string name,
            Type type
        )
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (
                !persistableMap.TryGetValue(name, out Type existingType)
                || (
                    (existingType.IsAbstract || existingType.IsInterface)
                    && !type.IsAbstract
                    && !type.IsInterface
                )
            )
            {
                persistableMap[name] = type;
            }
        }

        /// <summary>
        /// Gets the value of a member from an object.
        /// </summary>
        /// <param name="member">The MemberInfo of the member to get the value from.</param>
        /// <param name="obj">The object to get the member value from.</param>
        /// <returns>The value of the member.</returns>
        public static object GetMemberValue(MemberInfo member, object obj) =>
            member switch
            {
                FieldInfo field => field.GetValue(obj),
                PropertyInfo property => property.GetValue(obj),
                _ => throw new ArgumentException($"Unsupported member type: {member.GetType()}"),
            };

        /// <summary>
        /// Sets the value of a member on an object.
        /// </summary>
        /// <param name="member">The MemberInfo of the member to set the value on.</param>
        /// <param name="obj">The object to set the member value on.</param>
        /// <param name="value">The value to set.</param>
        public static void SetMemberValue(MemberInfo member, object obj, object value)
        {
            if (value == null)
            {
                return;
            }

            switch (member)
            {
                case FieldInfo field:
                    field.SetValue(obj, value);
                    break;
                case PropertyInfo property:
                    property.SetValue(obj, value);
                    break;
                default:
                    throw new ArgumentException($"Unsupported member type: {member.GetType()}");
            }
        }

        /// <summary>
        /// Gets the type of a member.
        /// </summary>
        /// <param name="info">The MemberInfo to get the type from.</param>
        /// <returns>The Type of the member.</returns>
        public static Type GetMemberType(MemberInfo info) =>
            info switch
            {
                FieldInfo field => field.FieldType,
                PropertyInfo property => property.PropertyType,
                _ => throw new ArgumentException($"Unsupported member type: {info.GetType()}"),
            };
    }

    /// <summary>
    /// Specifies that a class is persistable and can be serialized to XML.
    /// </summary>
    struct PersistableAttributes
    {
        public PersistableIncludeAttribute[] IncludeAttributes;
        public PersistableMemberAttribute MemberAttribute;
        public PersistableAttributeAttribute[] AttributeAttributes;
    }
}
