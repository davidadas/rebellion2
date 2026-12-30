using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Schema;
using NUnit.Framework;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Util.Serialization
{
    public enum TestEnum
    {
        Value1,
        Value2,
        Value3,
    }

    [PersistableObject]
    public interface ITestItem
    {
        [PersistableMember]
        string Name { get; set; }
    }

    [PersistableObject]
    public class SimpleItem : ITestItem
    {
        [PersistableMember]
        public string Name { get; set; }

        [PersistableMember]
        public int Value { get; set; }

        [PersistableMember]
        public TestEnum EnumValue { get; set; }

        [PersistableAttribute]
        public string AttributeVariable { get; set; }

        public string PublicVariable { get; set; }

        [PersistableIgnore]
        public string IgnoredPublicVariable { get; set; }

        /// <summary>
        /// Initializes a new instance of the SimpleItem class.
        /// </summary>
        public SimpleItem() { }
    }

    [PersistableObject]
    public class NestedItem
    {
        [PersistableMember]
        public string Identifier { get; set; }

        [PersistableMember]
        public List<SimpleItem> Items { get; set; }

        public string PublicVariable { get; set; }

        [PersistableIgnore]
        public string IgnoredPublicVariable { get; set; }

        /// <summary>
        /// Initializes a new instance of the NestedItem class.
        /// </summary>
        public NestedItem()
        {
            Items = new List<SimpleItem>();
        }
    }

    [PersistableObject]
    public class DeeplyNestedItem
    {
        [PersistableMember]
        public string Label { get; set; }

        [PersistableMember]
        public List<NestedItem> NestedItems { get; set; }

        public string PublicVariable { get; set; }

        [PersistableIgnore]
        public string IgnoredPublicVariable { get; set; }

        /// <summary>
        /// Initializes a new instance of the DeeplyNestedItem class.
        /// </summary>
        public DeeplyNestedItem()
        {
            NestedItems = new List<NestedItem>();
        }
    }

    [PersistableObject]
    public class InterfaceCollection
    {
        [PersistableMember]
        public List<ITestItem> Items { get; set; }

        public string PublicVariable { get; set; }

        [PersistableIgnore]
        public string IgnoredPublicVariable { get; set; }

        /// <summary>
        /// Initializes a new instance of the InterfaceCollection class.
        /// </summary>
        public InterfaceCollection()
        {
            Items = new List<ITestItem>();
        }
    }

    [PersistableObject]
    public abstract class PolymorphicItem
    {
        public string Name { get; set; }
    }

    [PersistableObject(Name = nameof(PolymorphicItem))]
    public sealed class ConcretePolymorphicItem : PolymorphicItem { }

    [PersistableObject]
    public sealed class PolymorphicItemCollection
    {
        public List<PolymorphicItem> Items { get; set; } = new List<PolymorphicItem>();
    }

    public class SimpleItemCollection : List<SimpleItem> { }

    [PersistableObject]
    public class SimpleItemWithDictionary
    {
        [PersistableMember]
        public string Name { get; set; }

        [PersistableMember]
        public Dictionary<string, int> StringIntDict { get; set; }

        [PersistableIgnore]
        public string IgnoredPublicVariable { get; set; }

        /// <summary>
        /// Initializes a new instance of the SimpleItemWithDictionary class.
        /// </summary>
        public SimpleItemWithDictionary()
        {
            StringIntDict = new Dictionary<string, int>();
        }
    }

    [PersistableObject]
    public class ComplexItemWithDictionary
    {
        [PersistableMember]
        public string Name { get; set; }

        [PersistableMember]
        public Dictionary<string, SimpleItem> StringObjectDict { get; set; }

        [PersistableIgnore]
        public string IgnoredPublicVariable { get; set; }

        /// <summary>
        /// Initializes a new instance of the ComplexItemWithDictionary class.
        /// </summary>
        public ComplexItemWithDictionary()
        {
            StringObjectDict = new Dictionary<string, SimpleItem>();
        }
    }

    [PersistableObject]
    public class ItemWithAttributes
    {
        [PersistableMember]
        public string Name { get; set; }

        [PersistableAttribute]
        public int AttributeValue { get; set; }

        [PersistableAttribute]
        public string AttributeString { get; set; }

        [PersistableAttribute]
        public TestEnum AttributeEnum { get; set; }

        /// <summary>
        /// Initializes a new instance of the ItemWithAttributes class.
        /// </summary>
        public ItemWithAttributes() { }
    }

    [PersistableObject]
    public class ItemWithCustomName
    {
        [PersistableMember(Name = "CustomNamedProperty")]
        public string Property { get; set; }

        [PersistableAttribute(Name = "CustomNamedAttribute")]
        public string Attribute { get; set; }

        /// <summary>
        /// Initializes a new instance of the ItemWithCustomName class.
        /// </summary>
        public ItemWithCustomName() { }
    }

    [PersistableObject]
    public class ItemWithNamedCollectionItems
    {
        [PersistableCollectionItem(Name = "Path")]
        public List<string> Paths { get; set; } = new List<string>();
    }

    [PersistableObject]
    public class ItemWithInlineCollection
    {
        [PersistableInlineCollection]
        public List<ITestItem> Items { get; set; } = new List<ITestItem>();
    }

    [PersistableObject]
    public class ItemWithNullInlineCollection
    {
        [PersistableInlineCollection]
        public List<ITestItem> Items { get; set; }
    }

    [PersistableObject]
    public class ItemWithIgnoredInlineCollection
    {
        [PersistableIgnore]
        [PersistableInlineCollection]
        public List<ITestItem> Items { get; set; } = new List<ITestItem>();
    }

    [PersistableObject]
    public class ItemWithInvalidInlineCollection
    {
        [PersistableInlineCollection]
        public IEnumerable<ITestItem> Items { get; set; } = new List<ITestItem>();
    }

    [PersistableObject]
    public class ItemWithMultipleInlineCollections
    {
        [PersistableInlineCollection]
        public List<ITestItem> First { get; set; } = new List<ITestItem>();

        [PersistableInlineCollection]
        public List<ITestItem> Second { get; set; } = new List<ITestItem>();
    }

    [PersistableObject]
    public class ItemWithInclude
    {
        [PersistableInclude(typeof(SimpleItem))]
        [PersistableInclude(typeof(NestedItem))]
        public ITestItem Item { get; set; }

        /// <summary>
        /// Initializes a new instance of the ItemWithInclude class.
        /// </summary>
        public ItemWithInclude() { }
    }

    [PersistableObject]
    public sealed class ItemWithIncludedRuntimeValue
    {
        [PersistableInclude(typeof(SimpleItem))]
        [PersistableInclude(typeof(NestedItem))]
        public object Value { get; set; }

        /// <summary>
        /// Creates an item whose value can use either configured runtime type.
        /// </summary>
        public ItemWithIncludedRuntimeValue() { }
    }

    [PersistableObject]
    public sealed class ItemWithRuntimeTypeName
    {
        [PersistableMember(UseTypeName = true)]
        public object Value { get; set; }

        /// <summary>
        /// Creates an item whose value uses its runtime type as its XML name.
        /// </summary>
        public ItemWithRuntimeTypeName() { }
    }

    public interface IConcurrentSerializationItem
    {
        int Value { get; set; }
        string Label { get; set; }
    }

    [PersistableObject]
    public sealed class ConcurrentSerializationItem<TFirst, TSecond> : IConcurrentSerializationItem
    {
        [PersistableMember]
        public int Value { get; set; }

        [PersistableAttribute]
        public string Label { get; set; }
    }

    [PersistableObject(Name = "CurrentAliasItem")]
    [PersistableReadAlias("LegacyAliasItem")]
    [PersistableReadAlias("DeprecatedAliasItem", Deprecated = true)]
    public class ReadAliasItem : ITestItem
    {
        public string Name { get; set; }

        [PersistableMember(Name = "CurrentValue")]
        [PersistableReadAlias("LegacyValue")]
        [PersistableReadAlias("DeprecatedValue", Deprecated = true)]
        public int Value { get; set; }

        [PersistableAttribute(Name = "CurrentID")]
        [PersistableReadAlias("LegacyID")]
        [PersistableReadAlias("DeprecatedID", Deprecated = true)]
        public string ID { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasDerivedItem : ReadAliasItem { }

    [PersistableObject]
    public sealed class ReadAliasSwitchContainer
    {
        [PersistableInclude(typeof(SimpleItem))]
        [PersistableInclude(typeof(ReadAliasItem))]
        public ITestItem Item { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasContainer
    {
        public List<ITestItem> Items { get; set; } = new List<ITestItem>();
    }

    [PersistableObject]
    public sealed class ReadAliasTypedContainer
    {
        public List<ReadAliasFirstItem> Items { get; set; } = new List<ReadAliasFirstItem>();
    }

    [PersistableObject]
    public sealed class ReadAliasAmbiguousIncludeContainer
    {
        [PersistableInclude(typeof(ReadAliasFirstItem))]
        [PersistableInclude(typeof(ReadAliasSecondItem))]
        public ITestItem Item { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasInlineContainer
    {
        [PersistableInlineCollection]
        public List<ITestItem> Items { get; set; } = new List<ITestItem>();
    }

    [PersistableObject]
    public sealed class ReadAliasIncludeContainer
    {
        [PersistableInclude(typeof(ReadAliasItem))]
        public ITestItem Item { get; set; }
    }

    [PersistableObject]
    public class ReadAliasAttributeBase
    {
        [PersistableAttribute(Name = "CurrentID")]
        [PersistableReadAlias("BaseLegacyID", Deprecated = true)]
        private string _legacyID = string.Empty;

        [PersistableIgnore]
        public string LegacyID => _legacyID;
    }

    [PersistableObject]
    public sealed class ReadAliasAttributeDerived : ReadAliasAttributeBase
    {
        [PersistableAttribute(Name = "CurrentID")]
        public string ID { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasMemberCollision
    {
        [PersistableMember(Name = "claimed")]
        public int First { get; set; }

        [PersistableReadAlias("claimed")]
        public int Second { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasAttributeCollision
    {
        [PersistableAttribute(Name = "claimed")]
        public int First { get; set; }

        [PersistableAttribute]
        [PersistableReadAlias("claimed")]
        public int Second { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasAttributeElementCollision
    {
        [PersistableMember(Name = "LegacyID")]
        public string Other { get; set; }

        [PersistableAttribute(Name = "CurrentID")]
        [PersistableReadAlias("LegacyID")]
        public string ID { get; set; }
    }

    [PersistableObject]
    public sealed class ReadAliasElementAttributeCollision
    {
        [PersistableReadAlias("CurrentID")]
        public string Other { get; set; }

        [PersistableAttribute(Name = "CurrentID")]
        public string ID { get; set; }
    }

    [PersistableObject]
    [PersistableReadAlias("AmbiguousReadAlias")]
    public sealed class ReadAliasFirstItem : ITestItem
    {
        public string Name { get; set; }
    }

    [PersistableObject]
    [PersistableReadAlias("AmbiguousReadAlias")]
    public sealed class ReadAliasSecondItem : ITestItem
    {
        public string Name { get; set; }
    }

    [TestFixture]
    public class GameSerializerTests
    {
        [Test]
        public void Deserialize_RuntimeTypeNamedMember_RestoresConcreteValue()
        {
            GameSerializer serializer = new(typeof(ItemWithRuntimeTypeName));
            ItemWithRuntimeTypeName source = new()
            {
                Value = new SimpleItem { Name = "concrete value", Value = 42 },
            };

            ItemWithRuntimeTypeName restored = (ItemWithRuntimeTypeName)DeserializeFromString(
                serializer,
                SerializeToString(serializer, source)
            );

            Assert.That(restored.Value, Is.TypeOf<SimpleItem>());
            Assert.That(((SimpleItem)restored.Value).Name, Is.EqualTo("concrete value"));
            Assert.That(((SimpleItem)restored.Value).Value, Is.EqualTo(42));
        }

        [Test]
        public void Serialize_MemberValueProvider_OverridesNestedValuesWithoutChangingSource()
        {
            NestedItem source = new()
            {
                Items = new List<SimpleItem>
                {
                    new SimpleItem { Name = "source", AttributeVariable = "source" },
                },
            };
            GameSerializer serializer = new(
                typeof(NestedItem),
                new GameSerializerSettings
                {
                    MemberValueProvider = (member, target) =>
                        member.Name
                            is nameof(SimpleItem.Name)
                                or nameof(SimpleItem.AttributeVariable)
                            ? "encoded"
                            : ReflectionHelper.GetMemberValue(member, target),
                }
            );

            NestedItem restored = (NestedItem)DeserializeFromString(
                serializer,
                SerializeToString(serializer, source)
            );

            Assert.That(restored.Items[0].Name, Is.EqualTo("encoded"));
            Assert.That(restored.Items[0].AttributeVariable, Is.EqualTo("encoded"));
            Assert.That(source.Items[0].Name, Is.EqualTo("source"));
            Assert.That(source.Items[0].AttributeVariable, Is.EqualTo("source"));
        }

        [Test]
        public void Serialize_MemberValueProviderReturnsNull_OmitsValue()
        {
            GameSerializer serializer = new(
                typeof(SimpleItem),
                new GameSerializerSettings
                {
                    MemberValueProvider = (member, target) =>
                        member.Name == nameof(SimpleItem.Name)
                            ? null
                            : ReflectionHelper.GetMemberValue(member, target),
                }
            );

            string xml = SerializeToString(serializer, new SimpleItem { Name = "source" });

            Assert.That(LoadDocument(xml).DocumentElement.SelectSingleNode("Name"), Is.Null);
        }

        [Test]
        public void Deserialize_SecondRoot_RejectsDocument()
        {
            GameSerializer serializer = new(typeof(SimpleItem));

            Assert.Throws<XmlException>(() =>
                DeserializeFromString(serializer, "<SimpleItem /><SimpleItem />")
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Serialize_LineBreakPreservationEnabled_RoundTripsTextAndAttributeValues(
            bool indent
        )
        {
            SimpleItem item = new SimpleItem
            {
                Name = "First line\r\nSecond line\rThird line\nFourth line",
                AttributeVariable = "First\r\nSecond\rThird\nFourth",
            };
            GameSerializer serializer = new GameSerializer(
                typeof(SimpleItem),
                new GameSerializerSettings
                {
                    Idendent = indent,
                    IgnoreWhitespace = false,
                    NewLineHandling = NewLineHandling.Entitize,
                }
            );

            string xml = SerializeToString(serializer, item);
            SimpleItem restored = (SimpleItem)DeserializeFromString(serializer, xml);

            Assert.AreEqual(item.Name, restored.Name);
            Assert.AreEqual(item.AttributeVariable, restored.AttributeVariable);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Serialize_WhitespacePreservationEnabled_RoundTripsNestedDictionaryText(
            bool indent
        )
        {
            ComplexItemWithDictionary item = new ComplexItemWithDictionary
            {
                StringObjectDict = new Dictionary<string, SimpleItem>
                {
                    {
                        "key",
                        new SimpleItem { Name = "\t\n  ", Value = 42 }
                    },
                },
            };
            GameSerializer serializer = new GameSerializer(
                typeof(ComplexItemWithDictionary),
                new GameSerializerSettings { Idendent = indent, IgnoreWhitespace = false }
            );

            string xml = SerializeToString(serializer, item);
            ComplexItemWithDictionary restored = (ComplexItemWithDictionary)DeserializeFromString(
                serializer,
                xml
            );

            Assert.AreEqual(
                item.StringObjectDict["key"].Name,
                restored.StringObjectDict["key"].Name
            );
            Assert.AreEqual(42, restored.StringObjectDict["key"].Value);
        }

        [Test]
        public void Serialize_CompactSettings_PreservesFormattedDocumentValues()
        {
            NestedItem item = new NestedItem
            {
                Identifier = "  leading and trailing  ",
                Items = new List<SimpleItem>
                {
                    new SimpleItem
                    {
                        Name = "First line\nSecond <line> & value",
                        Value = 42,
                        AttributeVariable = "An attribute & value",
                    },
                    new SimpleItem { Name = string.Empty, Value = -7 },
                },
            };
            GameSerializer formatted = new GameSerializer(typeof(NestedItem));
            GameSerializer compact = new GameSerializer(
                typeof(NestedItem),
                new GameSerializerSettings { Idendent = false }
            );

            string formattedXml = SerializeToString(formatted, item);
            string compactXml = SerializeToString(compact, item);
            NestedItem restored = (NestedItem)DeserializeFromString(compact, compactXml);

            Assert.AreEqual(LoadDocument(formattedXml).OuterXml, LoadDocument(compactXml).OuterXml);
            StringAssert.Contains("<NestedItem><Identifier>", compactXml);
            Assert.AreEqual(item.Identifier, restored.Identifier);
            Assert.AreEqual(item.Items[0].Name, restored.Items[0].Name);
            Assert.AreEqual(item.Items[0].AttributeVariable, restored.Items[0].AttributeVariable);
            CollectionAssert.AreEqual(
                item.Items.Select(value => value.Value),
                restored.Items.Select(value => value.Value)
            );
        }

        [Test]
        public void Serialize_IncludedRuntimeTypeChanges_UsesCurrentElementName()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithIncludedRuntimeValue));
            ItemWithIncludedRuntimeValue item = new ItemWithIncludedRuntimeValue
            {
                Value = new SimpleItem { Name = "First" },
            };
            SerializeToString(serializer, item);
            item.Value = new NestedItem { Identifier = "Second" };

            XmlDocument document = LoadDocument(SerializeToString(serializer, item));

            Assert.AreEqual(nameof(NestedItem), document.DocumentElement.FirstChild.Name);
        }

        [Test]
        public void Serialize_RuntimeTypeNameChanges_UsesCurrentElementName()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithRuntimeTypeName));
            ItemWithRuntimeTypeName item = new ItemWithRuntimeTypeName { Value = "First" };
            SerializeToString(serializer, item);
            item.Value = 42;

            XmlDocument document = LoadDocument(SerializeToString(serializer, item));

            Assert.AreEqual(nameof(Int32), document.DocumentElement.FirstChild.Name);
        }

        [Test]
        public void Serialize_NamedValuesChange_WritesCurrentPropertyAndAttributeValues()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithCustomName));
            ItemWithCustomName item = new ItemWithCustomName
            {
                Property = "First property",
                Attribute = "First attribute",
            };
            SerializeToString(serializer, item);
            item.Property = "Second property";
            item.Attribute = "Second attribute";

            XmlDocument document = LoadDocument(SerializeToString(serializer, item));

            Assert.AreEqual(
                "Second property",
                document.DocumentElement["CustomNamedProperty"].InnerText
            );
            Assert.AreEqual(
                "Second attribute",
                document.DocumentElement.GetAttribute("CustomNamedAttribute")
            );
        }

        [Test]
        public void Serialize_NamedCollectionChanges_RoundTripsCurrentItems()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithNamedCollectionItems));
            ItemWithNamedCollectionItems item = new ItemWithNamedCollectionItems
            {
                Paths = new List<string> { "First" },
            };
            SerializeToString(serializer, item);
            item.Paths = new List<string> { "Second", "Third" };

            string xml = SerializeToString(serializer, item);
            ItemWithNamedCollectionItems restored =
                (ItemWithNamedCollectionItems)DeserializeFromString(serializer, xml);

            CollectionAssert.AreEqual(item.Paths, restored.Paths);
        }

        [Test]
        public void GetPersistableTypes_RepeatedLookup_ReturnsCachedTypes()
        {
            IReadOnlyList<Type> first = ReflectionHelper.GetPersistableTypes(nameof(SimpleItem));
            IReadOnlyList<Type> second = ReflectionHelper.GetPersistableTypes(nameof(SimpleItem));

            Assert.AreSame(first, second);
            CollectionAssert.Contains(first, typeof(SimpleItem));
        }

        [Test]
        public void Serialize_NamedScalarCollectionItems_RoundTripsConfiguredElementName()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithNamedCollectionItems));
            ItemWithNamedCollectionItems item = new ItemWithNamedCollectionItems
            {
                Paths = new List<string> { "first", "second" },
            };

            string xml = SerializeToString(serializer, item);
            ItemWithNamedCollectionItems restored =
                (ItemWithNamedCollectionItems)DeserializeFromString(serializer, xml);

            StringAssert.Contains("<Path>first</Path>", xml);
            StringAssert.DoesNotContain("<String>", xml);
            CollectionAssert.AreEqual(item.Paths, restored.Paths);
        }

        [Test]
        public void Serialize_InlineCollection_RoundTripsWithoutWrapper()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInlineCollection));
            ItemWithInlineCollection item = new ItemWithInlineCollection
            {
                Items = new List<ITestItem>
                {
                    new SimpleItem { Name = "first" },
                    new SimpleItem { Name = "second" },
                },
            };

            string xml = SerializeToString(serializer, item);
            ItemWithInlineCollection restored = (ItemWithInlineCollection)DeserializeFromString(
                serializer,
                xml
            );

            StringAssert.Contains(
                "<ItemWithInlineCollection><SimpleItem>",
                xml.Replace("\r", "").Replace("\n", "").Replace("  ", "")
            );
            StringAssert.DoesNotContain("<Items>", xml);
            Assert.AreEqual(2, restored.Items.Count);
            Assert.AreEqual("first", restored.Items[0].Name);
            Assert.AreEqual("second", restored.Items[1].Name);
        }

        [Test]
        public void Serialize_RepeatedInlineCollectionInstances_UsesCurrentInstanceValues()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInlineCollection));
            ItemWithInlineCollection first = new ItemWithInlineCollection();
            first.Items.Add(new SimpleItem { Name = "first" });
            ItemWithInlineCollection second = new ItemWithInlineCollection();
            second.Items.Add(new SimpleItem { Name = "second" });

            SerializeToString(serializer, first);
            string xml = SerializeToString(serializer, second);

            StringAssert.Contains("<Name>second</Name>", xml);
            StringAssert.DoesNotContain("<Name>first</Name>", xml);
        }

        [Test]
        public void Deserialize_PreviouslyWrittenIgnoredInlineCollection_PreservesReadOnlyCompatibility()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithIgnoredInlineCollection));
            ItemWithIgnoredInlineCollection source = new ItemWithIgnoredInlineCollection();
            source.Items.Add(new SimpleItem { Name = "omitted" });
            string written = SerializeToString(serializer, source);
            const string xml =
                "<ItemWithIgnoredInlineCollection><SimpleItem><Name>loaded</Name></SimpleItem></ItemWithIgnoredInlineCollection>";

            ItemWithIgnoredInlineCollection restored =
                (ItemWithIgnoredInlineCollection)DeserializeFromString(serializer, xml);

            Assert.AreEqual("loaded", restored.Items.Single().Name);
            StringAssert.DoesNotContain("SimpleItem", written);
            Assert.AreEqual(written, SerializeToString(serializer, restored));
        }

        [Test]
        public void Deserialize_InlineCollectionWrapper_ThrowsInvalidOperationException()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInlineCollection));
            const string xml =
                "<ItemWithInlineCollection><Items><SimpleItem><Name>item</Name></SimpleItem></Items></ItemWithInlineCollection>";

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(serializer, xml)
            );

            StringAssert.Contains("Unknown element 'Items'", exception.Message);
        }

        [Test]
        public void Serialize_InlineCollection_AllowsEmptyCollection()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInlineCollection));

            string xml = SerializeToString(serializer, new ItemWithInlineCollection());
            ItemWithInlineCollection restored = (ItemWithInlineCollection)DeserializeFromString(
                serializer,
                xml
            );

            Assert.AreEqual(0, restored.Items.Count);
        }

        [Test]
        public void Deserialize_InlineCollection_RejectsUnknownChildType()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInlineCollection));
            const string xml = "<ItemWithInlineCollection><NestedItem/></ItemWithInlineCollection>";

            Assert.Throws<InvalidOperationException>(() => DeserializeFromString(serializer, xml));
        }

        [Test]
        public void Deserialize_InlineCollectionIgnoresUnknownElements_SkipsUnknownChildType()
        {
            Type skippedObjectType = null;
            string skippedElementName = null;
            GameSerializer serializer = new GameSerializer(
                typeof(ItemWithInlineCollection),
                new GameSerializerSettings
                {
                    IgnoreUnknownElements = true,
                    UnknownElementSkipped = (objectType, elementName) =>
                    {
                        skippedObjectType = objectType;
                        skippedElementName = elementName;
                    },
                }
            );
            const string xml =
                "<ItemWithInlineCollection><SimpleItem><Name>known</Name></SimpleItem><UnknownItem/><SimpleItem><Name>also-known</Name></SimpleItem></ItemWithInlineCollection>";

            ItemWithInlineCollection item = (ItemWithInlineCollection)DeserializeFromString(
                serializer,
                xml
            );

            Assert.AreEqual(2, item.Items.Count);
            Assert.AreEqual("known", item.Items[0].Name);
            Assert.AreEqual("also-known", item.Items[1].Name);
            Assert.AreEqual(typeof(ItemWithInlineCollection), skippedObjectType);
            Assert.AreEqual("UnknownItem", skippedElementName);
        }

        [Test]
        public void Serialize_InlineCollection_RejectsNullCollection()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithNullInlineCollection));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                SerializeToString(serializer, new ItemWithNullInlineCollection())
            );

            StringAssert.Contains("cannot be null", exception.Message);
        }

        [Test]
        public void Deserialize_InlineCollection_RejectsNullCollection()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithNullInlineCollection));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(serializer, "<ItemWithNullInlineCollection/>")
            );

            StringAssert.Contains("must be initialized", exception.Message);
        }

        [Test]
        public void Deserialize_OverlayLeaf_ReplacesDefaultValue()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            XmlDocument defaults = LoadDocument(
                "<SimpleItem><Name>base</Name><Value>1</Value></SimpleItem>"
            );
            XmlDocument overlay = LoadDocument("<SimpleItem><Value>2</Value></SimpleItem>");

            SimpleItem restored = (SimpleItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("base", restored.Name);
            Assert.AreEqual(2, restored.Value);
        }

        [Test]
        public void Deserialize_OverlayElementMissingFromDefaults_AppendsToDefaults()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            XmlDocument defaults = LoadDocument("<SimpleItem><Name>base</Name></SimpleItem>");
            XmlDocument overlay = LoadDocument("<SimpleItem><Value>7</Value></SimpleItem>");

            SimpleItem restored = (SimpleItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("base", restored.Name);
            Assert.AreEqual(7, restored.Value);
        }

        [Test]
        public void Deserialize_OverlayCollection_ReplacesCollectionWholesale()
        {
            GameSerializer serializer = new GameSerializer(typeof(NestedItem));
            XmlDocument defaults = LoadDocument(
                "<NestedItem><Identifier>base</Identifier><Items>"
                    + "<SimpleItem><Name>first</Name></SimpleItem>"
                    + "<SimpleItem><Name>second</Name></SimpleItem>"
                    + "</Items></NestedItem>"
            );
            XmlDocument overlay = LoadDocument(
                "<NestedItem><Items><SimpleItem><Name>only</Name></SimpleItem></Items></NestedItem>"
            );

            NestedItem restored = (NestedItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("base", restored.Identifier);
            Assert.AreEqual(1, restored.Items.Count);
            Assert.AreEqual("only", restored.Items[0].Name);
        }

        [TestCase(1, 0)]
        [TestCase(1, 1)]
        [TestCase(1, 2)]
        [TestCase(2, 0)]
        [TestCase(2, 1)]
        [TestCase(2, 2)]
        public void Deserialize_OverlayCollectionSize_ReplacesAllItems(
            int defaultCount,
            int overlayCount
        )
        {
            GameSerializer serializer = new GameSerializer(typeof(NestedItem));
            string initial = string.Concat(
                Enumerable
                    .Range(0, defaultCount)
                    .Select(_ => "<SimpleItem><Name>base</Name><Value>1</Value></SimpleItem>")
            );
            string replacement = string.Concat(
                Enumerable
                    .Range(0, overlayCount)
                    .Select(index => $"<SimpleItem><Value>{index + 2}</Value></SimpleItem>")
            );
            XmlDocument defaults = LoadDocument(
                $"<NestedItem><Identifier>base</Identifier><Items>{initial}</Items></NestedItem>"
            );
            XmlDocument overlay = LoadDocument(
                $"<NestedItem><Items>{replacement}</Items></NestedItem>"
            );

            NestedItem restored = (NestedItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("base", restored.Identifier);
            CollectionAssert.AreEqual(
                Enumerable.Range(2, overlayCount),
                restored.Items.Select(item => item.Value)
            );
            Assert.IsTrue(restored.Items.All(item => item.Name == null));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Deserialize_OverlayCollectionTypeChange_ReplacesAllItems(bool reverse)
        {
            GameSerializer serializer = new GameSerializer(typeof(InterfaceCollection));
            string initial = reverse
                ? "<ReadAliasItem><Name>base</Name><CurrentValue>1</CurrentValue></ReadAliasItem>"
                : "<SimpleItem><Name>base</Name><Value>1</Value></SimpleItem>";
            string replacement = reverse
                ? "<SimpleItem><Value>2</Value></SimpleItem>"
                : "<LegacyAliasItem><CurrentValue>2</CurrentValue></LegacyAliasItem>";

            InterfaceCollection restored = (InterfaceCollection)
                serializer.Deserialize(
                    LoadDocument(
                        $"<InterfaceCollection><Items>{initial}</Items></InterfaceCollection>"
                    ),
                    LoadDocument(
                        $"<InterfaceCollection><Items>{replacement}</Items></InterfaceCollection>"
                    )
                );

            Assert.AreEqual(1, restored.Items.Count);
            Assert.IsInstanceOf(
                reverse ? typeof(SimpleItem) : typeof(ReadAliasItem),
                restored.Items.Single()
            );
            Assert.IsNull(restored.Items.Single().Name);
        }

        [Test]
        public void Deserialize_OverlayAttribute_ReplacesDefaultAttribute()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            XmlDocument defaults = LoadDocument(
                "<SimpleItem AttributeVariable=\"base\"><Name>kept</Name></SimpleItem>"
            );
            XmlDocument overlay = LoadDocument("<SimpleItem AttributeVariable=\"override\"/>");

            SimpleItem restored = (SimpleItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("override", restored.AttributeVariable);
            Assert.AreEqual("kept", restored.Name);
        }

        [Test]
        public void Deserialize_LayeredDocuments_DoesNotModifyInputs()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            XmlDocument defaults = LoadDocument(
                "<SimpleItem><Name>base</Name><Value>1</Value></SimpleItem>"
            );
            XmlDocument overlay = LoadDocument("<SimpleItem><Value>2</Value></SimpleItem>");
            string defaultsXml = defaults.OuterXml;
            string overlayXml = overlay.OuterXml;

            serializer.Deserialize(defaults, overlay);

            Assert.AreEqual(defaultsXml, defaults.OuterXml);
            Assert.AreEqual(overlayXml, overlay.OuterXml);
        }

        [TestCase(false, "ReadAliasItem")]
        [TestCase(true, "ReadAliasItem")]
        [TestCase(false, "LegacyAliasItem")]
        [TestCase(true, "LegacyAliasItem")]
        public void Deserialize_OverlayIncludedTypeChange_ReplacesConcreteType(
            bool reverse,
            string aliasName
        )
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasSwitchContainer));
            string initial = reverse
                ? $"<{aliasName}><Name>base</Name><CurrentValue>1</CurrentValue></{aliasName}>"
                : "<SimpleItem><Name>base</Name><Value>1</Value></SimpleItem>";
            string replacement = reverse
                ? "<SimpleItem><Value>2</Value></SimpleItem>"
                : $"<{aliasName}><CurrentValue>2</CurrentValue></{aliasName}>";
            XmlDocument defaults = LoadDocument(
                $"<ReadAliasSwitchContainer>{initial}</ReadAliasSwitchContainer>"
            );
            XmlDocument overlay = LoadDocument(
                $"<ReadAliasSwitchContainer>{replacement}</ReadAliasSwitchContainer>"
            );
            string defaultsXml = defaults.OuterXml;
            string overlayXml = overlay.OuterXml;

            ReadAliasSwitchContainer restored = (ReadAliasSwitchContainer)
                serializer.Deserialize(defaults, overlay);

            Assert.IsInstanceOf(
                reverse ? typeof(SimpleItem) : typeof(ReadAliasItem),
                restored.Item
            );
            Assert.AreEqual(
                2,
                reverse ? ((SimpleItem)restored.Item).Value : ((ReadAliasItem)restored.Item).Value
            );
            Assert.IsNull(restored.Item.Name);
            Assert.AreEqual(defaultsXml, defaults.OuterXml);
            Assert.AreEqual(overlayXml, overlay.OuterXml);
        }

        [TestCase("CurrentAliasItem", "LegacyAliasItem")]
        [TestCase("LegacyAliasItem", "CurrentAliasItem")]
        [TestCase("ReadAliasItem", "DeprecatedAliasItem")]
        public void Deserialize_OverlayRootAlias_MergesSameType(
            string defaultName,
            string overlayName
        )
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            XmlDocument defaults = LoadDocument(
                $"<{defaultName}><Name>base</Name><CurrentValue>1</CurrentValue></{defaultName}>"
            );
            XmlDocument overlay = LoadDocument(
                $"<{overlayName}><LegacyValue>2</LegacyValue></{overlayName}>"
            );

            ReadAliasItem restored = (ReadAliasItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("base", restored.Name);
            Assert.AreEqual(2, restored.Value);
        }

        [TestCase("CurrentValue", "LegacyValue")]
        [TestCase("LegacyValue", "CurrentValue")]
        [TestCase("Value", "DeprecatedValue")]
        public void Deserialize_OverlayMemberAlias_ReplacesSameMember(
            string defaultName,
            string overlayName
        )
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            XmlDocument defaults = LoadDocument(
                $"<ReadAliasItem><{defaultName}>1</{defaultName}></ReadAliasItem>"
            );
            XmlDocument overlay = LoadDocument(
                $"<ReadAliasItem><{overlayName}>2</{overlayName}></ReadAliasItem>"
            );
            string defaultsXml = defaults.OuterXml;
            string overlayXml = overlay.OuterXml;

            ReadAliasItem restored = (ReadAliasItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual(2, restored.Value);
            Assert.AreEqual(defaultsXml, defaults.OuterXml);
            Assert.AreEqual(overlayXml, overlay.OuterXml);
        }

        [TestCase("CurrentID", "LegacyID", false, false)]
        [TestCase("LegacyID", "CurrentID", false, false)]
        [TestCase("CurrentID", "DeprecatedID", false, true)]
        [TestCase("LegacyID", "CurrentID", true, false)]
        [TestCase("LegacyID", "DeprecatedID", true, true)]
        public void Deserialize_OverlayAttributeAlias_ReplacesSameMember(
            string defaultName,
            string overlayName,
            bool defaultAsElement,
            bool overlayAsElement
        )
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            XmlDocument defaults = LoadDocument(
                defaultAsElement
                    ? $"<ReadAliasItem><{defaultName}>base</{defaultName}></ReadAliasItem>"
                    : $"<ReadAliasItem {defaultName}=\"base\"/>"
            );
            XmlDocument overlay = LoadDocument(
                overlayAsElement
                    ? $"<ReadAliasItem><{overlayName}>override</{overlayName}></ReadAliasItem>"
                    : $"<ReadAliasItem {overlayName}=\"override\"/>"
            );

            ReadAliasItem restored = (ReadAliasItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("override", restored.ID);
        }

        [TestCase("ReadAliasItem", "ReadAliasItem")]
        [TestCase("LegacyAliasItem", "DeprecatedAliasItem")]
        public void Deserialize_OverlayNestedAlias_ReplacesSameMember(
            string defaultName,
            string overlayName
        )
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasIncludeContainer));
            XmlDocument defaults = LoadDocument(
                $"<ReadAliasIncludeContainer><{defaultName}><Name>base</Name><CurrentValue>1</CurrentValue></{defaultName}></ReadAliasIncludeContainer>"
            );
            XmlDocument overlay = LoadDocument(
                $"<ReadAliasIncludeContainer><{overlayName}><LegacyValue>2</LegacyValue></{overlayName}></ReadAliasIncludeContainer>"
            );

            ReadAliasIncludeContainer restored = (ReadAliasIncludeContainer)
                serializer.Deserialize(defaults, overlay);

            Assert.AreEqual(2, ((ReadAliasItem)restored.Item).Value);
            Assert.AreEqual("base", restored.Item.Name);
        }

        [Test]
        public void Deserialize_OverlayUnknownAttribute_KeepsDefaultElement()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            XmlDocument defaults = LoadDocument(
                "<ReadAliasItem><CurrentValue>1</CurrentValue></ReadAliasItem>"
            );
            XmlDocument overlay = LoadDocument("<ReadAliasItem LegacyValue=\"ignored\"/>");

            ReadAliasItem restored = (ReadAliasItem)serializer.Deserialize(defaults, overlay);

            Assert.AreEqual(1, restored.Value);
        }

        [Test]
        public void Deserialize_OverlayNestedAttributeAlias_ReplacesSameMember()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasIncludeContainer));
            XmlDocument defaults = LoadDocument(
                "<ReadAliasIncludeContainer><ReadAliasItem CurrentID=\"base\"/></ReadAliasIncludeContainer>"
            );
            XmlDocument overlay = LoadDocument(
                "<ReadAliasIncludeContainer><ReadAliasItem LegacyID=\"override\"/></ReadAliasIncludeContainer>"
            );

            ReadAliasIncludeContainer restored = (ReadAliasIncludeContainer)
                serializer.Deserialize(defaults, overlay);

            Assert.AreEqual("override", ((ReadAliasItem)restored.Item).ID);
        }

        [Test]
        public void Deserialize_OverlayCollectionMemberAlias_ReplacesSameMember()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasContainer));
            XmlDocument defaults = LoadDocument(
                "<ReadAliasContainer><Items><ReadAliasItem><CurrentValue>1</CurrentValue></ReadAliasItem></Items></ReadAliasContainer>"
            );
            XmlDocument overlay = LoadDocument(
                "<ReadAliasContainer><Items><ReadAliasItem><LegacyValue>2</LegacyValue></ReadAliasItem></Items></ReadAliasContainer>"
            );

            ReadAliasContainer restored = (ReadAliasContainer)
                serializer.Deserialize(defaults, overlay);

            Assert.AreEqual(2, ((ReadAliasItem)restored.Items.Single()).Value);
        }

        [TestCase("<ReadAliasItem CurrentID=\"first\" LegacyID=\"second\"/>")]
        [TestCase(
            "<ReadAliasItem><CurrentValue>1</CurrentValue><LegacyValue>2</LegacyValue></ReadAliasItem>"
        )]
        public void Deserialize_OverlayDuplicateMemberAliases_Throws(string overlayXml)
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));

            Assert.Throws<InvalidOperationException>(() =>
                serializer.Deserialize(LoadDocument("<ReadAliasItem/>"), LoadDocument(overlayXml))
            );
        }

        [Test]
        public void Deserialize_OverlayRootMismatch_ThrowsInvalidDataException()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            XmlDocument defaults = LoadDocument("<SimpleItem><Name>base</Name></SimpleItem>");
            XmlDocument overlay = LoadDocument(
                "<NestedItem><Identifier>x</Identifier></NestedItem>"
            );

            Assert.Throws<InvalidDataException>(() => serializer.Deserialize(defaults, overlay));
        }

        [Test]
        public void Serialize_InlineCollection_RejectsNullItem()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInlineCollection));
            ItemWithInlineCollection item = new ItemWithInlineCollection();
            item.Items.Add(null);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                SerializeToString(serializer, item)
            );

            StringAssert.Contains("cannot contain null items", exception.Message);
        }

        [Test]
        public void Serialize_InlineCollection_RejectsNonListCollection()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInvalidInlineCollection));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                SerializeToString(serializer, new ItemWithInvalidInlineCollection())
            );

            StringAssert.Contains("must be a mutable generic IList", exception.Message);
        }

        [Test]
        public void Serialize_InlineCollection_RejectsMultipleInlineMembers()
        {
            GameSerializer serializer = new GameSerializer(
                typeof(ItemWithMultipleInlineCollections)
            );

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                SerializeToString(serializer, new ItemWithMultipleInlineCollections())
            );

            StringAssert.Contains("more than one inline collection", exception.Message);
        }

        [Test]
        public void Serialize_SingleObject_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            SimpleItem item = new SimpleItem
            {
                Name = "SingleObject",
                Value = 42,
                EnumValue = TestEnum.Value1,
                AttributeVariable = "AttributeValue",
                PublicVariable = "PublicValue",
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem AttributeVariable=""AttributeValue"">
  <Name>SingleObject</Name>
  <Value>42</Value>
  <EnumValue>Value1</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
</SimpleItem>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_ItemWithAttributes_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithAttributes));
            ItemWithAttributes item = new ItemWithAttributes
            {
                Name = "AttributeItem",
                AttributeValue = 42,
                AttributeString = "StringAttribute",
                AttributeEnum = TestEnum.Value2,
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ItemWithAttributes AttributeValue=""42"" AttributeString=""StringAttribute"" AttributeEnum=""Value2"">
  <Name>AttributeItem</Name>
</ItemWithAttributes>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_MixedMemberAndAttribute_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            SimpleItem item = new SimpleItem
            {
                Name = "MixedItem",
                Value = 100,
                EnumValue = TestEnum.Value3,
                AttributeVariable = "AttributeValue",
                PublicVariable = "PublicValue",
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem AttributeVariable=""AttributeValue"">
  <Name>MixedItem</Name>
  <Value>100</Value>
  <EnumValue>Value3</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
</SimpleItem>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_SimpleItem_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            SimpleItem item = new SimpleItem
            {
                Name = "Item1",
                Value = 42,
                EnumValue = TestEnum.Value2,
                PublicVariable = "PublicValue",
                IgnoredPublicVariable = "IgnoredValue",
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem>
  <Name>Item1</Name>
  <Value>42</Value>
  <EnumValue>Value2</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
</SimpleItem>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
            Assert.IsFalse(
                serializedXml.Contains("IgnoredPublicVariable"),
                "Serialized XML should not contain ignored public variable."
            );
        }

        [Test]
        public void Serialize_NestedItem_IgnoresIgnoredPublicVariables()
        {
            GameSerializer serializer = new GameSerializer(typeof(NestedItem));
            NestedItem nestedItem = new NestedItem
            {
                Identifier = "Nested1",
                PublicVariable = "NestedPublicValue",
                IgnoredPublicVariable = "NestedIgnoredValue",
                Items = new List<SimpleItem>
                {
                    new SimpleItem
                    {
                        Name = "Simple1",
                        Value = 10,
                        EnumValue = TestEnum.Value1,
                        PublicVariable = "SimplePublicValue",
                        IgnoredPublicVariable = "SimpleIgnoredValue",
                    },
                },
            };

            string serializedXml = SerializeToString(serializer, nestedItem);

            Assert.IsTrue(serializedXml.Contains("<Identifier>Nested1</Identifier>"));
            Assert.IsTrue(
                serializedXml.Contains("<PublicVariable>NestedPublicValue</PublicVariable>")
            );
            Assert.IsFalse(serializedXml.Contains("NestedIgnoredValue"));
            Assert.IsTrue(serializedXml.Contains("<Name>Simple1</Name>"));
            Assert.IsTrue(
                serializedXml.Contains("<PublicVariable>SimplePublicValue</PublicVariable>")
            );
            Assert.IsFalse(serializedXml.Contains("SimpleIgnoredValue"));
        }

        [Test]
        public void Serialize_DeeplyNestedItem_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(DeeplyNestedItem));
            DeeplyNestedItem deepItem = new DeeplyNestedItem
            {
                Label = "DeepItem",
                PublicVariable = "DeepPublicValue",
                NestedItems = new List<NestedItem>
                {
                    new NestedItem
                    {
                        Identifier = "Nested1",
                        PublicVariable = "NestedPublicValue1",
                        Items = new List<SimpleItem>
                        {
                            new SimpleItem
                            {
                                Name = "Simple1",
                                Value = 10,
                                EnumValue = TestEnum.Value1,
                                PublicVariable = "SimplePublicValue1",
                            },
                            new SimpleItem
                            {
                                Name = "Simple2",
                                Value = 20,
                                EnumValue = TestEnum.Value2,
                                PublicVariable = "SimplePublicValue2",
                            },
                        },
                    },
                    new NestedItem
                    {
                        Identifier = "Nested2",
                        PublicVariable = "NestedPublicValue2",
                        Items = new List<SimpleItem>
                        {
                            new SimpleItem
                            {
                                Name = "Simple3",
                                Value = 30,
                                EnumValue = TestEnum.Value3,
                                PublicVariable = "SimplePublicValue3",
                            },
                        },
                    },
                },
            };

            string serializedXml = SerializeToString(serializer, deepItem);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<DeeplyNestedItem>
  <Label>DeepItem</Label>
  <NestedItems>
    <NestedItem>
      <Identifier>Nested1</Identifier>
      <Items>
        <SimpleItem>
          <Name>Simple1</Name>
          <Value>10</Value>
          <EnumValue>Value1</EnumValue>
          <PublicVariable>SimplePublicValue1</PublicVariable>
        </SimpleItem>
        <SimpleItem>
          <Name>Simple2</Name>
          <Value>20</Value>
          <EnumValue>Value2</EnumValue>
          <PublicVariable>SimplePublicValue2</PublicVariable>
        </SimpleItem>
      </Items>
      <PublicVariable>NestedPublicValue1</PublicVariable>
    </NestedItem>
    <NestedItem>
      <Identifier>Nested2</Identifier>
      <Items>
        <SimpleItem>
          <Name>Simple3</Name>
          <Value>30</Value>
          <EnumValue>Value3</EnumValue>
          <PublicVariable>SimplePublicValue3</PublicVariable>
        </SimpleItem>
      </Items>
      <PublicVariable>NestedPublicValue2</PublicVariable>
    </NestedItem>
  </NestedItems>
  <PublicVariable>DeepPublicValue</PublicVariable>
</DeeplyNestedItem>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_InterfaceCollection_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(InterfaceCollection));
            InterfaceCollection interfaceCollection = new InterfaceCollection
            {
                Items = new List<ITestItem>
                {
                    new SimpleItem
                    {
                        Name = "InterfaceItem1",
                        Value = 100,
                        EnumValue = TestEnum.Value1,
                        PublicVariable = "PublicValue1",
                    },
                    new SimpleItem
                    {
                        Name = "InterfaceItem2",
                        Value = 200,
                        EnumValue = TestEnum.Value2,
                        PublicVariable = "PublicValue2",
                    },
                },
                PublicVariable = "CollectionPublicValue",
            };

            string serializedXml = SerializeToString(serializer, interfaceCollection);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<InterfaceCollection>
  <Items>
    <SimpleItem>
      <Name>InterfaceItem1</Name>
      <Value>100</Value>
      <EnumValue>Value1</EnumValue>
      <PublicVariable>PublicValue1</PublicVariable>
    </SimpleItem>
    <SimpleItem>
      <Name>InterfaceItem2</Name>
      <Value>200</Value>
      <EnumValue>Value2</EnumValue>
      <PublicVariable>PublicValue2</PublicVariable>
    </SimpleItem>
  </Items>
  <PublicVariable>CollectionPublicValue</PublicVariable>
</InterfaceCollection>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_AbstractCollectionWithAliasedElement_RoundTripsConcreteType()
        {
            GameSerializer serializer = new GameSerializer(typeof(PolymorphicItemCollection));
            PolymorphicItemCollection collection = new PolymorphicItemCollection
            {
                Items = new List<PolymorphicItem>
                {
                    new ConcretePolymorphicItem { Name = "Concrete item" },
                },
            };

            string xml = SerializeToString(serializer, collection);
            PolymorphicItemCollection restored = (PolymorphicItemCollection)DeserializeFromString(
                serializer,
                xml
            );

            StringAssert.Contains("<PolymorphicItem>", xml);
            Assert.IsInstanceOf<ConcretePolymorphicItem>(restored.Items.Single());
            Assert.AreEqual("Concrete item", restored.Items.Single().Name);
        }

        [Test]
        public void Serialize_NestedItem_WithInterfaceAndDeeplyNested_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(DeeplyNestedItem));
            DeeplyNestedItem deeplyNestedItem = new DeeplyNestedItem
            {
                Label = "ComplexDeep",
                PublicVariable = "DeepPublicValue",
                NestedItems = new List<NestedItem>
                {
                    new NestedItem
                    {
                        Identifier = "Layer1",
                        PublicVariable = "NestedPublicValue",
                        Items = new List<SimpleItem>
                        {
                            new SimpleItem
                            {
                                Name = "DeepItem1",
                                Value = 300,
                                EnumValue = TestEnum.Value1,
                                PublicVariable = "SimplePublicValue1",
                            },
                            new SimpleItem
                            {
                                Name = "DeepItem2",
                                Value = 400,
                                EnumValue = TestEnum.Value2,
                                PublicVariable = "SimplePublicValue2",
                            },
                        },
                    },
                },
            };

            string serializedXml = SerializeToString(serializer, deeplyNestedItem);

            Assert.IsTrue(serializedXml.Contains("<Label>ComplexDeep</Label>"));
            Assert.IsTrue(serializedXml.Contains("<Identifier>Layer1</Identifier>"));
            Assert.IsTrue(serializedXml.Contains("<Name>DeepItem1</Name>"));
            Assert.IsTrue(serializedXml.Contains("<EnumValue>Value1</EnumValue>"));
            Assert.IsTrue(
                serializedXml.Contains("<PublicVariable>DeepPublicValue</PublicVariable>")
            );
            Assert.IsTrue(
                serializedXml.Contains("<PublicVariable>NestedPublicValue</PublicVariable>")
            );
            Assert.IsTrue(
                serializedXml.Contains("<PublicVariable>SimplePublicValue1</PublicVariable>")
            );
        }

        [Test]
        public void Serialize_PublicVariableWithoutAttribute_IsIncludedInXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            SimpleItem item = new SimpleItem
            {
                Name = "TestItem",
                Value = 100,
                EnumValue = TestEnum.Value3,
                PublicVariable = "This should be serialized",
            };

            string serializedXml = SerializeToString(serializer, item);
            Assert.IsTrue(
                serializedXml.Contains(
                    "<PublicVariable>This should be serialized</PublicVariable>"
                ),
                "Serialized XML should include the public variable without PersistableMember attribute."
            );
        }

        [Test]
        public void Serialize_SimpleItemWithDictionary_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItemWithDictionary));
            SimpleItemWithDictionary item = new SimpleItemWithDictionary
            {
                Name = "DictItem",
                StringIntDict = new Dictionary<string, int> { { "Key1", 10 }, { "Key2", 20 } },
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItemWithDictionary>
  <Name>DictItem</Name>
  <StringIntDict>
    <Entry>
      <Key>Key1</Key>
      <Value>10</Value>
    </Entry>
    <Entry>
      <Key>Key2</Key>
      <Value>20</Value>
    </Entry>
  </StringIntDict>
</SimpleItemWithDictionary>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_ComplexItemWithDictionary_ReturnsExpectedXml()
        {
            GameSerializer serializer = new GameSerializer(typeof(ComplexItemWithDictionary));
            ComplexItemWithDictionary item = new ComplexItemWithDictionary
            {
                Name = "ComplexDictItem",
                StringObjectDict = new Dictionary<string, SimpleItem>
                {
                    {
                        "ObjectKey1",
                        new SimpleItem
                        {
                            Name = "Item1",
                            Value = 100,
                            EnumValue = TestEnum.Value1,
                            PublicVariable = "PublicValue1",
                        }
                    },
                    {
                        "ObjectKey2",
                        new SimpleItem
                        {
                            Name = "Item2",
                            Value = 200,
                            EnumValue = TestEnum.Value2,
                            PublicVariable = "PublicValue2",
                        }
                    },
                },
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ComplexItemWithDictionary>
  <Name>ComplexDictItem</Name>
  <StringObjectDict>
    <Entry>
      <Key>ObjectKey1</Key>
      <Value>
        <SimpleItem>
          <Name>Item1</Name>
          <Value>100</Value>
          <EnumValue>Value1</EnumValue>
          <PublicVariable>PublicValue1</PublicVariable>
        </SimpleItem>
      </Value>
    </Entry>
    <Entry>
      <Key>ObjectKey2</Key>
      <Value>
        <SimpleItem>
          <Name>Item2</Name>
          <Value>200</Value>
          <EnumValue>Value2</EnumValue>
          <PublicVariable>PublicValue2</PublicVariable>
        </SimpleItem>
      </Value>
    </Entry>
  </StringObjectDict>
</ComplexItemWithDictionary>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_ArrayOfSimpleItems_ReturnsExpectedXml()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                RootName = "SimpleItems",
            };
            GameSerializer serializer = new GameSerializer(typeof(List<SimpleItem>), settings);
            List<SimpleItem> items = new List<SimpleItem>
            {
                new SimpleItem
                {
                    Name = "Item1",
                    Value = 10,
                    EnumValue = TestEnum.Value1,
                    PublicVariable = "Public1",
                },
                new SimpleItem
                {
                    Name = "Item2",
                    Value = 20,
                    EnumValue = TestEnum.Value2,
                    PublicVariable = "Public2",
                },
                new SimpleItem
                {
                    Name = "Item3",
                    Value = 30,
                    EnumValue = TestEnum.Value3,
                    PublicVariable = "Public3",
                },
            };

            string serializedXml = SerializeToString(serializer, items);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItems>
  <SimpleItem>
    <Name>Item1</Name>
    <Value>10</Value>
    <EnumValue>Value1</EnumValue>
    <PublicVariable>Public1</PublicVariable>
  </SimpleItem>
  <SimpleItem>
    <Name>Item2</Name>
    <Value>20</Value>
    <EnumValue>Value2</EnumValue>
    <PublicVariable>Public2</PublicVariable>
  </SimpleItem>
  <SimpleItem>
    <Name>Item3</Name>
    <Value>30</Value>
    <EnumValue>Value3</EnumValue>
    <PublicVariable>Public3</PublicVariable>
  </SimpleItem>
</SimpleItems>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_IntArray_ReturnsExpectedXml()
        {
            GameSerializerSettings settings = new GameSerializerSettings { RootName = "IntArray" };
            GameSerializer serializer = new GameSerializer(typeof(int[]), settings);
            int[] array = new int[] { 1, 2, 3, 4, 5 };

            string serializedXml = SerializeToString(serializer, array);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<IntArray>
  <Int32>1</Int32>
  <Int32>2</Int32>
  <Int32>3</Int32>
  <Int32>4</Int32>
  <Int32>5</Int32>
</IntArray>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_StringArray_ReturnsExpectedXml()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                RootName = "StringArray",
            };
            GameSerializer serializer = new GameSerializer(typeof(string[]), settings);
            string[] array = new string[] { "One", "Two", "Three", "Four", "Five" };

            string serializedXml = SerializeToString(serializer, array);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<StringArray>
  <String>One</String>
  <String>Two</String>
  <String>Three</String>
  <String>Four</String>
  <String>Five</String>
</StringArray>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_FloatArray_ReturnsExpectedXml()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                RootName = "FloatArray",
            };
            GameSerializer serializer = new GameSerializer(typeof(float[]), settings);
            float[] array = new float[] { 1.1f, 2.2f, 3.3f, 4.4f, 5.5f };

            string serializedXml = SerializeToString(serializer, array);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<FloatArray>
  <Single>1.1</Single>
  <Single>2.2</Single>
  <Single>3.3</Single>
  <Single>4.4</Single>
  <Single>5.5</Single>
</FloatArray>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_EnumArray_ReturnsExpectedXml()
        {
            GameSerializerSettings settings = new GameSerializerSettings { RootName = "EnumArray" };
            GameSerializer serializer = new GameSerializer(typeof(TestEnum[]), settings);
            TestEnum[] array = new TestEnum[] { TestEnum.Value1, TestEnum.Value2, TestEnum.Value3 };

            string serializedXml = SerializeToString(serializer, array);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<EnumArray>
  <TestEnum>Value1</TestEnum>
  <TestEnum>Value2</TestEnum>
  <TestEnum>Value3</TestEnum>
</EnumArray>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should match expected XML."
            );
        }

        [Test]
        public void Serialize_ItemWithCustomName_UsesCustomName()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithCustomName));
            ItemWithCustomName item = new ItemWithCustomName
            {
                Property = "TestValue",
                Attribute = "TestAttr",
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ItemWithCustomName CustomNamedAttribute=""TestAttr"">
  <CustomNamedProperty>TestValue</CustomNamedProperty>
</ItemWithCustomName>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should use the custom property name."
            );
        }

        [Test]
        public void Serialize_ItemWithInclude_UsesActualType()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInclude));
            ItemWithInclude item = new ItemWithInclude
            {
                Item = new SimpleItem { Name = "SimpleItemName", Value = 42 },
            };

            string serializedXml = SerializeToString(serializer, item);
            string expectedXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ItemWithInclude>
  <SimpleItem>
    <Name>SimpleItemName</Name>
    <Value>42</Value>
    <EnumValue>Value1</EnumValue>
  </SimpleItem>
</ItemWithInclude>";

            Assert.AreEqual(
                expectedXml.Trim(),
                serializedXml.Trim(),
                "Serialized XML should use the actual type name for the included item."
            );
        }

        [Test]
        public void Deserialize_SingleObject_ReturnsExpectedObject()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem AttributeVariable=""AttributeValue"">
  <Name>SingleObject</Name>
  <Value>42</Value>
  <EnumValue>Value1</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
</SimpleItem>";

            SimpleItem deserialized = (SimpleItem)DeserializeFromString(serializer, xmlInput);

            Assert.IsNotNull(deserialized);
            Assert.AreEqual("SingleObject", deserialized.Name);
            Assert.AreEqual(42, deserialized.Value);
            Assert.AreEqual(TestEnum.Value1, deserialized.EnumValue);
            Assert.AreEqual("AttributeValue", deserialized.AttributeVariable);
            Assert.AreEqual("PublicValue", deserialized.PublicVariable);
        }

        [Test]
        public void Deserialize_ItemWithAttributes_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithAttributes));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ItemWithAttributes AttributeValue=""42"" AttributeString=""StringAttribute"" AttributeEnum=""Value2"">
  <Name>AttributeItem</Name>
</ItemWithAttributes>";

            ItemWithAttributes deserialized = (ItemWithAttributes)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.AreEqual("AttributeItem", deserialized.Name);
            Assert.AreEqual(42, deserialized.AttributeValue);
            Assert.AreEqual("StringAttribute", deserialized.AttributeString);
            Assert.AreEqual(TestEnum.Value2, deserialized.AttributeEnum);
        }

        [Test]
        public void Deserialize_MixedMemberAndAttribute_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem AttributeVariable=""AttributeValue"">
  <Name>MixedItem</Name>
  <Value>100</Value>
  <EnumValue>Value3</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
</SimpleItem>";

            SimpleItem deserialized = (SimpleItem)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual("MixedItem", deserialized.Name);
            Assert.AreEqual(100, deserialized.Value);
            Assert.AreEqual(TestEnum.Value3, deserialized.EnumValue);
            Assert.AreEqual("AttributeValue", deserialized.AttributeVariable);
            Assert.AreEqual("PublicValue", deserialized.PublicVariable);
        }

        [Test]
        public void Deserialize_SimpleItem_DoesNotIgnoreIgnoredPublicVariable()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem>
  <Name>Item1</Name>
  <Value>42</Value>
  <EnumValue>Value2</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
  <IgnoredPublicVariable>IgnoredValue</IgnoredPublicVariable>
</SimpleItem>";

            SimpleItem deserialized = (SimpleItem)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual("Item1", deserialized.Name);
            Assert.AreEqual(42, deserialized.Value);
            Assert.AreEqual(TestEnum.Value2, deserialized.EnumValue);
            Assert.AreEqual("PublicValue", deserialized.PublicVariable);
            Assert.AreEqual("IgnoredValue", deserialized.IgnoredPublicVariable);
        }

        [Test]
        public void Deserialize_NestedItem_DoesNotIgnoreIgnoredPublicVariables()
        {
            GameSerializer serializer = new GameSerializer(typeof(NestedItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<NestedItem>
  <Identifier>Nested1</Identifier>
  <Items>
    <SimpleItem>
      <Name>Simple1</Name>
      <Value>10</Value>
      <EnumValue>Value1</EnumValue>
      <PublicVariable>SimplePublicValue</PublicVariable>
      <IgnoredPublicVariable>SimpleIgnoredValue</IgnoredPublicVariable>
    </SimpleItem>
  </Items>
  <PublicVariable>NestedPublicValue</PublicVariable>
  <IgnoredPublicVariable>NestedIgnoredValue</IgnoredPublicVariable>
</NestedItem>";

            NestedItem deserialized = (NestedItem)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual("Nested1", deserialized.Identifier);
            Assert.AreEqual("NestedPublicValue", deserialized.PublicVariable);
            Assert.AreEqual("NestedIgnoredValue", deserialized.IgnoredPublicVariable);
            Assert.AreEqual(1, deserialized.Items.Count);
            Assert.AreEqual("Simple1", deserialized.Items[0].Name);
            Assert.AreEqual("SimplePublicValue", deserialized.Items[0].PublicVariable);
            Assert.AreEqual("SimpleIgnoredValue", deserialized.Items[0].IgnoredPublicVariable);
        }

        [Test]
        public void Deserialize_SimpleItem_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem>
  <Name>Item1</Name>
  <Value>42</Value>
  <EnumValue>Value2</EnumValue>
  <PublicVariable>PublicValue</PublicVariable>
</SimpleItem>";

            SimpleItem deserialized = (SimpleItem)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual("Item1", deserialized.Name);
            Assert.AreEqual(42, deserialized.Value);
            Assert.AreEqual(TestEnum.Value2, deserialized.EnumValue);
            Assert.AreEqual("PublicValue", deserialized.PublicVariable);
        }

        [Test]
        public void Deserialize_DeeplyNestedItem_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(DeeplyNestedItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<DeeplyNestedItem>
  <Label>DeepItem</Label>
  <NestedItems>
    <NestedItem>
      <Identifier>Nested1</Identifier>
      <Items>
        <SimpleItem>
          <Name>Simple1</Name>
          <Value>10</Value>
          <EnumValue>Value1</EnumValue>
          <PublicVariable>SimplePublicValue1</PublicVariable>
        </SimpleItem>
        <SimpleItem>
          <Name>Simple2</Name>
          <Value>20</Value>
          <EnumValue>Value2</EnumValue>
          <PublicVariable>SimplePublicValue2</PublicVariable>
        </SimpleItem>
      </Items>
      <PublicVariable>NestedPublicValue</PublicVariable>
    </NestedItem>
  </NestedItems>
  <PublicVariable>DeepPublicValue</PublicVariable>
</DeeplyNestedItem>";

            DeeplyNestedItem deserialized = (DeeplyNestedItem)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.AreEqual("DeepItem", deserialized.Label);
            Assert.AreEqual("DeepPublicValue", deserialized.PublicVariable);
            Assert.AreEqual(1, deserialized.NestedItems.Count);
            Assert.AreEqual("Nested1", deserialized.NestedItems[0].Identifier);
            Assert.AreEqual("NestedPublicValue", deserialized.NestedItems[0].PublicVariable);
            Assert.AreEqual("Simple1", deserialized.NestedItems[0].Items[0].Name);
            Assert.AreEqual(10, deserialized.NestedItems[0].Items[0].Value);
            Assert.AreEqual(TestEnum.Value1, deserialized.NestedItems[0].Items[0].EnumValue);
            Assert.AreEqual(
                "SimplePublicValue1",
                deserialized.NestedItems[0].Items[0].PublicVariable
            );
        }

        [Test]
        public void Deserialize_InterfaceCollection_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(InterfaceCollection));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<InterfaceCollection>
  <Items>
    <SimpleItem>
      <Name>InterfaceItem1</Name>
      <Value>100</Value>
      <EnumValue>Value1</EnumValue>
      <PublicVariable>PublicValue1</PublicVariable>
    </SimpleItem>
  </Items>
  <PublicVariable>CollectionPublicValue</PublicVariable>
</InterfaceCollection>";

            InterfaceCollection deserialized = (InterfaceCollection)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.AreEqual(1, deserialized.Items.Count);
            Assert.AreEqual("InterfaceItem1", deserialized.Items[0].Name);
            Assert.AreEqual(100, ((SimpleItem)deserialized.Items[0]).Value);
            Assert.AreEqual(TestEnum.Value1, ((SimpleItem)deserialized.Items[0]).EnumValue);
            Assert.AreEqual("PublicValue1", ((SimpleItem)deserialized.Items[0]).PublicVariable);
            Assert.AreEqual("CollectionPublicValue", deserialized.PublicVariable);
        }

        [Test]
        public void Deserialize_PublicVariableWithoutAttribute_IsDeserialized()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem>
  <Name>TestItem</Name>
  <Value>100</Value>
  <EnumValue>Value3</EnumValue>
  <PublicVariable>This should be deserialized</PublicVariable>
</SimpleItem>";

            SimpleItem deserialized = (SimpleItem)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual("TestItem", deserialized.Name);
            Assert.AreEqual(100, deserialized.Value);
            Assert.AreEqual(TestEnum.Value3, deserialized.EnumValue);
            Assert.AreEqual(
                "This should be deserialized",
                deserialized.PublicVariable,
                "Public variable without PersistableMember attribute should be deserialized."
            );
        }

        [Test]
        public void Deserialize_SimpleItemWithDictionary_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItemWithDictionary));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItemWithDictionary>
  <Name>DictItem</Name>
  <StringIntDict>
    <Entry>
      <Key>Key1</Key>
      <Value>10</Value>
    </Entry>
    <Entry>
      <Key>Key2</Key>
      <Value>20</Value>
    </Entry>
  </StringIntDict>
</SimpleItemWithDictionary>";

            SimpleItemWithDictionary deserialized = (SimpleItemWithDictionary)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.AreEqual("DictItem", deserialized.Name);
            Assert.AreEqual(2, deserialized.StringIntDict.Count);
            Assert.AreEqual(10, deserialized.StringIntDict["Key1"]);
            Assert.AreEqual(20, deserialized.StringIntDict["Key2"]);
        }

        [Test]
        public void Deserialize_ComplexItemWithDictionary_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(ComplexItemWithDictionary));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ComplexItemWithDictionary>
  <Name>ComplexDictItem</Name>
  <StringObjectDict>
    <Entry>
      <Key>ObjectKey1</Key>
      <Value>
        <SimpleItem>
          <Name>Item1</Name>
          <Value>100</Value>
          <EnumValue>Value1</EnumValue>
          <PublicVariable>PublicValue1</PublicVariable>
        </SimpleItem>
      </Value>
    </Entry>
    <Entry>
      <Key>ObjectKey2</Key>
      <Value>
        <SimpleItem>
          <Name>Item2</Name>
          <Value>200</Value>
          <EnumValue>Value2</EnumValue>
          <PublicVariable>PublicValue2</PublicVariable>
        </SimpleItem>
      </Value>
    </Entry>
  </StringObjectDict>
</ComplexItemWithDictionary>";

            ComplexItemWithDictionary deserialized =
                (ComplexItemWithDictionary)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual("ComplexDictItem", deserialized.Name);
            Assert.AreEqual(2, deserialized.StringObjectDict.Count);
            Assert.AreEqual("Item1", deserialized.StringObjectDict["ObjectKey1"].Name);
            Assert.AreEqual(100, deserialized.StringObjectDict["ObjectKey1"].Value);
            Assert.AreEqual(TestEnum.Value1, deserialized.StringObjectDict["ObjectKey1"].EnumValue);
            Assert.AreEqual(
                "PublicValue1",
                deserialized.StringObjectDict["ObjectKey1"].PublicVariable
            );
            Assert.AreEqual("Item2", deserialized.StringObjectDict["ObjectKey2"].Name);
            Assert.AreEqual(200, deserialized.StringObjectDict["ObjectKey2"].Value);
            Assert.AreEqual(TestEnum.Value2, deserialized.StringObjectDict["ObjectKey2"].EnumValue);
            Assert.AreEqual(
                "PublicValue2",
                deserialized.StringObjectDict["ObjectKey2"].PublicVariable
            );
        }

        [Test]
        public void Deserialize_ArrayOfSimpleItems_RetainsObjectProperties()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                RootName = "SimpleItems",
            };
            GameSerializer serializer = new GameSerializer(typeof(List<SimpleItem>), settings);
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ArrayOfSimpleItem>
  <SimpleItem>
    <Name>Item1</Name>
    <Value>10</Value>
    <EnumValue>Value1</EnumValue>
    <PublicVariable>Public1</PublicVariable>
  </SimpleItem>
  <SimpleItem>
    <Name>Item2</Name>
    <Value>20</Value>
    <EnumValue>Value2</EnumValue>
    <PublicVariable>Public2</PublicVariable>
  </SimpleItem>
  <SimpleItem>
    <Name>Item3</Name>
    <Value>30</Value>
    <EnumValue>Value3</EnumValue>
    <PublicVariable>Public3</PublicVariable>
  </SimpleItem>
</ArrayOfSimpleItem>";

            List<SimpleItem> deserialized =
                (List<SimpleItem>)DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual(3, deserialized.Count);
            Assert.AreEqual("Item1", deserialized[0].Name);
            Assert.AreEqual(10, deserialized[0].Value);
            Assert.AreEqual(TestEnum.Value1, deserialized[0].EnumValue);
            Assert.AreEqual("Public1", deserialized[0].PublicVariable);
            Assert.AreEqual("Item2", deserialized[1].Name);
            Assert.AreEqual(20, deserialized[1].Value);
            Assert.AreEqual(TestEnum.Value2, deserialized[1].EnumValue);
            Assert.AreEqual("Public2", deserialized[1].PublicVariable);
            Assert.AreEqual("Item3", deserialized[2].Name);
            Assert.AreEqual(30, deserialized[2].Value);
            Assert.AreEqual(TestEnum.Value3, deserialized[2].EnumValue);
            Assert.AreEqual("Public3", deserialized[2].PublicVariable);
        }

        [Test]
        public void Deserialize_ListSubclass_RetainsObjectProperties()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItemCollection));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItemCollection>
  <SimpleItem>
    <Name>Item1</Name>
    <Value>10</Value>
    <EnumValue>Value1</EnumValue>
    <PublicVariable>Public1</PublicVariable>
  </SimpleItem>
  <SimpleItem>
    <Name>Item2</Name>
    <Value>20</Value>
    <EnumValue>Value2</EnumValue>
    <PublicVariable>Public2</PublicVariable>
  </SimpleItem>
</SimpleItemCollection>";

            SimpleItemCollection deserialized = (SimpleItemCollection)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.AreEqual(2, deserialized.Count);
            Assert.AreEqual("Item1", deserialized[0].Name);
            Assert.AreEqual(10, deserialized[0].Value);
            Assert.AreEqual(TestEnum.Value1, deserialized[0].EnumValue);
            Assert.AreEqual("Public1", deserialized[0].PublicVariable);
            Assert.AreEqual("Item2", deserialized[1].Name);
            Assert.AreEqual(20, deserialized[1].Value);
            Assert.AreEqual(TestEnum.Value2, deserialized[1].EnumValue);
            Assert.AreEqual("Public2", deserialized[1].PublicVariable);
        }

        [Test]
        public void Deserialize_IntArray_RetainsValues()
        {
            GameSerializerSettings settings = new GameSerializerSettings { RootName = "IntArray" };
            GameSerializer serializer = new GameSerializer(typeof(int[]), settings);
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<IntArray>
  <Int32>1</Int32>
  <Int32>2</Int32>
  <Int32>3</Int32>
  <Int32>4</Int32>
  <Int32>5</Int32>
</IntArray>";

            int[] deserialized = (int[])DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual(5, deserialized.Length);
            Assert.AreEqual(1, deserialized[0]);
            Assert.AreEqual(2, deserialized[1]);
            Assert.AreEqual(3, deserialized[2]);
            Assert.AreEqual(4, deserialized[3]);
            Assert.AreEqual(5, deserialized[4]);
        }

        [Test]
        public void Deserialize_StringArray_RetainsValues()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                RootName = "StringArray",
            };
            GameSerializer serializer = new GameSerializer(typeof(string[]), settings);
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<StringArray>
  <String>One</String>
  <String>Two</String>
  <String>Three</String>
  <String>Four</String>
  <String>Five</String>
</StringArray>";

            string[] deserialized = (string[])DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual(5, deserialized.Length);
            Assert.AreEqual("One", deserialized[0]);
            Assert.AreEqual("Two", deserialized[1]);
            Assert.AreEqual("Three", deserialized[2]);
            Assert.AreEqual("Four", deserialized[3]);
            Assert.AreEqual("Five", deserialized[4]);
        }

        [Test]
        public void Deserialize_FloatArray_RetainsValues()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                RootName = "FloatArray",
            };
            GameSerializer serializer = new GameSerializer(typeof(float[]), settings);
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<FloatArray>
  <Single>1.1</Single>
  <Single>2.2</Single>
  <Single>3.3</Single>
  <Single>4.4</Single>
  <Single>5.5</Single>
</FloatArray>";

            float[] deserialized = (float[])DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual(5, deserialized.Length);
            Assert.AreEqual(1.1f, deserialized[0], 0.0001f);
            Assert.AreEqual(2.2f, deserialized[1], 0.0001f);
            Assert.AreEqual(3.3f, deserialized[2], 0.0001f);
            Assert.AreEqual(4.4f, deserialized[3], 0.0001f);
            Assert.AreEqual(5.5f, deserialized[4], 0.0001f);
        }

        [Test]
        public void Deserialize_EnumArray_RetainsValues()
        {
            GameSerializerSettings settings = new GameSerializerSettings { RootName = "EnumArray" };
            GameSerializer serializer = new GameSerializer(typeof(TestEnum[]), settings);
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<EnumArray>
  <TestEnum>Value1</TestEnum>
  <TestEnum>Value2</TestEnum>
  <TestEnum>Value3</TestEnum>
</EnumArray>";

            TestEnum[] deserialized = (TestEnum[])DeserializeFromString(serializer, xmlInput);

            Assert.AreEqual(3, deserialized.Length);
            Assert.AreEqual(TestEnum.Value1, deserialized[0]);
            Assert.AreEqual(TestEnum.Value2, deserialized[1]);
            Assert.AreEqual(TestEnum.Value3, deserialized[2]);
        }

        [Test]
        public void Deserialize_ItemWithCustomName_UsesCustomName()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithCustomName));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ItemWithCustomName CustomNamedAttribute=""TestAttr"">
  <CustomNamedProperty>TestValue</CustomNamedProperty>
</ItemWithCustomName>";

            ItemWithCustomName deserialized = (ItemWithCustomName)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.AreEqual(
                "TestValue",
                deserialized.Property,
                "Deserialized value should match the input for the custom-named property."
            );
            Assert.AreEqual(
                "TestAttr",
                deserialized.Attribute,
                "Deserialized value should match the input for the custom-named attribute."
            );
        }

        [Test]
        public void Deserialize_ItemWithInclude_UsesActualType()
        {
            GameSerializer serializer = new GameSerializer(typeof(ItemWithInclude));
            string xmlInput =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<ItemWithInclude>
  <SimpleItem>
    <Name>SimpleItemName</Name>
    <Value>42</Value>
  </SimpleItem>
</ItemWithInclude>";

            ItemWithInclude deserialized = (ItemWithInclude)DeserializeFromString(
                serializer,
                xmlInput
            );

            Assert.IsNotNull(deserialized.Item);
            Assert.IsInstanceOf<SimpleItem>(deserialized.Item);
            SimpleItem simpleItem = (SimpleItem)deserialized.Item;
            Assert.AreEqual("SimpleItemName", simpleItem.Name);
            Assert.AreEqual(42, simpleItem.Value);
        }

        [Test]
        public void Deserialize_UnknownElement_ThrowsInvalidOperationException()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xml =
                "<?xml version=\"1.0\"?><SimpleItem><Name>x</Name><UnknownField>oops</UnknownField></SimpleItem>";

            Assert.Throws<InvalidOperationException>(() => DeserializeFromString(serializer, xml));
        }

        [Test]
        public void Deserialize_UnknownElementWhenIgnored_SkipsElementAndInvokesCallback()
        {
            Type skippedObjectType = null;
            string skippedElementName = null;
            GameSerializerSettings settings = new GameSerializerSettings
            {
                IgnoreUnknownElements = true,
                UnknownElementSkipped = (objectType, elementName) =>
                {
                    skippedObjectType = objectType;
                    skippedElementName = elementName;
                },
            };
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem), settings);
            string xml =
                "<?xml version=\"1.0\"?><SimpleItem><Name>x</Name><UnknownField><Nested>oops</Nested></UnknownField><Value>42</Value></SimpleItem>";

            SimpleItem item = (SimpleItem)DeserializeFromString(serializer, xml);

            Assert.AreEqual("x", item.Name);
            Assert.AreEqual(42, item.Value);
            Assert.AreEqual(typeof(SimpleItem), skippedObjectType);
            Assert.AreEqual("UnknownField", skippedElementName);
        }

        [Test]
        public void Deserialize_WithSchema_ValidXml_Succeeds()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                Schemas = BuildSimpleItemSchema(),
            };
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem), settings);
            string xml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem>
  <Name>Valid</Name>
  <Value>1</Value>
</SimpleItem>";

            Assert.DoesNotThrow(() => DeserializeFromString(serializer, xml));
        }

        [Test]
        public void Deserialize_WithSchema_InvalidXml_ThrowsXmlSchemaValidationException()
        {
            GameSerializerSettings settings = new GameSerializerSettings
            {
                Schemas = BuildSimpleItemSchema(),
            };
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem), settings);
            string xml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<SimpleItem>
  <Name>Invalid</Name>
  <Value>0</Value>
</SimpleItem>";

            Assert.Throws<XmlSchemaValidationException>(() =>
                DeserializeFromString(serializer, xml)
            );
        }

        [Test]
        public void DeserializeNode_StreamContainingMatchingElement_ReturnsDeserializedObject()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            SimpleItem original = new SimpleItem { Name = "NodeTest", Value = 7 };
            string xml = SerializeToString(serializer, original);

            SimpleItem result;
            using (MemoryStream stream = new MemoryStream())
            using (StreamWriter writer = new StreamWriter(stream))
            {
                writer.Write(xml);
                writer.Flush();
                stream.Seek(0, SeekOrigin.Begin);
                result = serializer.DeserializeNode<SimpleItem>(stream);
            }

            Assert.AreEqual("NodeTest", result.Name);
            Assert.AreEqual(7, result.Value);
        }

        [Test]
        public void DeserializeNode_ElementNotFound_ThrowsInvalidDataException()
        {
            GameSerializer serializer = new GameSerializer(typeof(SimpleItem));
            string xml = "<?xml version=\"1.0\"?><UnrelatedRoot><Child/></UnrelatedRoot>";

            Assert.Throws<InvalidDataException>(() =>
            {
                using MemoryStream stream = new MemoryStream();
                using StreamWriter writer = new StreamWriter(stream);
                writer.Write(xml);
                writer.Flush();
                stream.Seek(0, SeekOrigin.Begin);
                serializer.DeserializeNode<SimpleItem>(stream);
            });
        }

        [Test]
        public async Task Serialize_ConcurrentColdTypes_RoundTripsEveryIndependentValueAsync()
        {
            Type[] scalarTypes =
            {
                typeof(int),
                typeof(long),
                typeof(string),
                typeof(byte),
                typeof(short),
                typeof(double),
                typeof(float),
                typeof(decimal),
                typeof(DateTime),
                typeof(Guid),
                typeof(bool),
                typeof(char),
                typeof(ulong),
                typeof(uint),
                typeof(ushort),
                typeof(sbyte),
            };
            Type[] markers = scalarTypes
                .Concat(scalarTypes.Select(type => type.MakeArrayType()))
                .ToArray();
            const int workerCount = 8;
            int typesPerWorker = markers.Length * markers.Length / workerCount;
            using Barrier start = new Barrier(workerCount);
            Task<int>[] workers = Enumerable
                .Range(0, workerCount)
                .Select(worker =>
                    Task.Factory.StartNew(
                        () =>
                        {
                            if (!start.SignalAndWait(TimeSpan.FromSeconds(10)))
                                throw new TimeoutException(
                                    "Serialization workers did not start together."
                                );
                            for (int index = 0; index < typesPerWorker; index++)
                            {
                                int expected = worker * typesPerWorker + index;
                                Type type = typeof(ConcurrentSerializationItem<,>).MakeGenericType(
                                    markers[expected / markers.Length],
                                    markers[expected % markers.Length]
                                );
                                IConcurrentSerializationItem item = (IConcurrentSerializationItem)
                                    Activator.CreateInstance(type);
                                item.Value = expected;
                                item.Label = "Independent " + expected;
                                GameSerializer serializer = new GameSerializer(
                                    type,
                                    new GameSerializerSettings { RootName = "Item" }
                                );
                                using StringWriter xml = new StringWriter();
                                serializer.Serialize(xml, item);
                                using StringReader input = new StringReader(xml.ToString());
                                IConcurrentSerializationItem restored =
                                    (IConcurrentSerializationItem)serializer.Deserialize(input);
                                if (restored.Value != expected || restored.Label != item.Label)
                                    throw new InvalidDataException(
                                        "Concurrent serialization changed an independent value."
                                    );
                            }
                            return typesPerWorker;
                        },
                        CancellationToken.None,
                        TaskCreationOptions.LongRunning,
                        TaskScheduler.Default
                    )
                )
                .ToArray();

            Task<int[]> all = Task.WhenAll(workers);
            Task finished = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(30)));
            Assert.That(finished, Is.SameAs(all), "Concurrent serialization did not complete.");
            int[] completed = await all;

            Assert.That(completed.Sum(), Is.EqualTo(markers.Length * markers.Length));
        }

        [TestCase("CurrentValue")]
        [TestCase("LegacyValue")]
        [TestCase("DeprecatedValue")]
        public void Deserialize_StackedMemberNames_ReadsValue(string name)
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            ReadAliasItem item = (ReadAliasItem)DeserializeFromString(
                serializer,
                $"<ReadAliasItem><{name}>42</{name}></ReadAliasItem>"
            );

            Assert.AreEqual(42, item.Value);
        }

        [TestCase("CurrentID")]
        [TestCase("LegacyID")]
        [TestCase("DeprecatedID")]
        public void Deserialize_StackedAttributeNames_ReadsValue(string name)
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            ReadAliasItem item = (ReadAliasItem)DeserializeFromString(
                serializer,
                $"<ReadAliasItem {name}=\"item\"/>"
            );

            Assert.AreEqual("item", item.ID);
        }

        [TestCase("LegacyID")]
        [TestCase("DeprecatedID")]
        public void Deserialize_AttributeAliasAsElement_ReadsValue(string name)
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));
            ReadAliasItem item = (ReadAliasItem)DeserializeFromString(
                serializer,
                $"<ReadAliasItem><{name}>item</{name}></ReadAliasItem>"
            );

            Assert.AreEqual("item", item.ID);
        }

        [TestCase("CurrentAliasItem")]
        [TestCase("LegacyAliasItem")]
        [TestCase("DeprecatedAliasItem")]
        public void Deserialize_StackedTypeNames_ResolvesPolymorphicItem(string name)
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasContainer));
            ReadAliasContainer item = (ReadAliasContainer)DeserializeFromString(
                serializer,
                $"<ReadAliasContainer><Items><{name}><CurrentValue>42</CurrentValue></{name}></Items></ReadAliasContainer>"
            );

            Assert.AreEqual(42, ((ReadAliasItem)item.Items.Single()).Value);
        }

        [TestCase("LegacyAliasItem")]
        [TestCase("DeprecatedAliasItem")]
        public void Deserialize_InlineTypeAliasWithUnknownSkipping_KeepsKnownItem(string name)
        {
            GameSerializer serializer = new GameSerializer(
                typeof(ReadAliasInlineContainer),
                new GameSerializerSettings { IgnoreUnknownElements = true }
            );
            ReadAliasInlineContainer item = (ReadAliasInlineContainer)DeserializeFromString(
                serializer,
                $"<ReadAliasInlineContainer><{name}><CurrentValue>42</CurrentValue></{name}></ReadAliasInlineContainer>"
            );

            Assert.AreEqual(42, ((ReadAliasItem)item.Items.Single()).Value);
        }

        [TestCase("CurrentID")]
        [TestCase("LegacyID")]
        [TestCase("DeprecatedID")]
        public void Deserialize_InheritedPublicAttribute_ReadsValue(string name)
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasDerivedItem));

            ReadAliasDerivedItem restored = (ReadAliasDerivedItem)DeserializeFromString(
                serializer,
                $"<ReadAliasDerivedItem {name}=\"inherited\"/>"
            );

            Assert.AreEqual("inherited", restored.ID);
        }

        [Test]
        public void Deserialize_ShadowedBaseAttributeAlias_ReadsInheritedField()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasAttributeDerived));
            ReadAliasAttributeDerived item = (ReadAliasAttributeDerived)DeserializeFromString(
                serializer,
                "<ReadAliasAttributeDerived CurrentID=\"current\" BaseLegacyID=\"legacy\"/>"
            );

            Assert.AreEqual("legacy", item.LegacyID);
            Assert.AreEqual("current", item.ID);
        }

        [Test]
        public void Deserialize_IncludedTypeAlias_ResolvesMember()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasIncludeContainer));
            ReadAliasIncludeContainer item = (ReadAliasIncludeContainer)DeserializeFromString(
                serializer,
                "<ReadAliasIncludeContainer><LegacyAliasItem><CurrentValue>42</CurrentValue></LegacyAliasItem></ReadAliasIncludeContainer>"
            );

            Assert.AreEqual(42, ((ReadAliasItem)item.Item).Value);
        }

        [TestCase("StrongAdvantageTrackPath")]
        [TestCase("AdvantageTrackPath")]
        [TestCase("DisadvantageTrackPath")]
        public void Serialize_SingleItemReadAlias_WritesACanonicalPlaylist(string name)
        {
            GameSerializer serializer = new(typeof(StrategyMusicTheme));
            var music = (StrategyMusicTheme)DeserializeFromString(
                serializer,
                $"<StrategyMusicTheme><{name}>Pack/one</{name}></StrategyMusicTheme>"
            );

            XmlDocument document = LoadDocument(SerializeToString(serializer, music));

            Assert.IsNull(document.DocumentElement.SelectSingleNode(name));
            Assert.AreEqual(
                "Pack/one",
                document.DocumentElement.SelectSingleNode(name + "s/Path").InnerText
            );
        }

        [Test]
        public void Deserialize_EmptySingleItemAlias_KeepsThePlaylistUnassigned()
        {
            GameSerializer serializer = new(typeof(StrategyMusicTheme));
            var music = (StrategyMusicTheme)DeserializeFromString(
                serializer,
                "<StrategyMusicTheme><AdvantageTrackPath/></StrategyMusicTheme>"
            );

            Assert.That(music.AdvantageTrackPaths, Is.Empty);
        }

        [Test]
        public void Deserialize_AttributesOnSingleItemAlias_RejectsInvalidScalar()
        {
            GameSerializer serializer = new(typeof(StrategyMusicTheme));
            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<StrategyMusicTheme><AdvantageTrackPath Volume='1'>Pack/one</AdvantageTrackPath></StrategyMusicTheme>"
                )
            );
        }

        [Test]
        public void Deserialize_PlaylistAndSingleItemAlias_RejectsDuplicateMusicAssignments()
        {
            GameSerializer serializer = new(typeof(StrategyMusicTheme));
            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<StrategyMusicTheme><AdvantageTrackPath>Pack/one</AdvantageTrackPath><AdvantageTrackPaths><Path>Pack/two</Path></AdvantageTrackPaths></StrategyMusicTheme>"
                )
            );
        }

        [Test]
        public void Serialize_DeserializedAliases_WritesCanonicalNames()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasContainer));
            ReadAliasContainer item = (ReadAliasContainer)DeserializeFromString(
                serializer,
                "<ReadAliasContainer><Items><DeprecatedAliasItem DeprecatedID=\"item\"><DeprecatedValue>42</DeprecatedValue></DeprecatedAliasItem></Items></ReadAliasContainer>"
            );

            XmlDocument document = LoadDocument(SerializeToString(serializer, item));
            XmlElement element = (XmlElement)
                document.DocumentElement.SelectSingleNode("Items/CurrentAliasItem");
            Assert.IsNotNull(element);
            Assert.AreEqual("item", element.GetAttribute("CurrentID"));
            Assert.AreEqual("42", element.SelectSingleNode("CurrentValue").InnerText);
            Assert.IsFalse(element.HasAttribute("DeprecatedID"));
            Assert.IsFalse(element.HasAttribute("LegacyID"));
            Assert.IsNull(element.SelectSingleNode("DeprecatedValue"));
        }

        [TestCase("ReadAliasItem")]
        [TestCase("CurrentAliasItem")]
        [TestCase("LegacyAliasItem")]
        [TestCase("DeprecatedAliasItem")]
        public void DeserializeNode_TypeReadNames_FindsNestedElement(string name)
        {
            using MemoryStream input = new MemoryStream(
                Encoding.UTF8.GetBytes(
                    $"<Envelope><{name}><CurrentValue>42</CurrentValue></{name}></Envelope>"
                )
            );

            ReadAliasItem item = new GameSerializer(
                typeof(ReadAliasItem)
            ).DeserializeNode<ReadAliasItem>(input);

            Assert.AreEqual(42, item.Value);
        }

        [Test]
        public void DeserializeNode_ExplicitElementName_KeepsCallerSelection()
        {
            using MemoryStream input = new MemoryStream(
                Encoding.UTF8.GetBytes(
                    "<Envelope><LegacyAliasItem><CurrentValue>1</CurrentValue></LegacyAliasItem><Selected><CurrentValue>2</CurrentValue></Selected></Envelope>"
                )
            );

            ReadAliasItem item = new GameSerializer(
                typeof(ReadAliasItem)
            ).DeserializeNode<ReadAliasItem>(input, "Selected");

            Assert.AreEqual(2, item.Value);
        }

        [TestCase(typeof(ReadAliasMemberCollision))]
        [TestCase(typeof(ReadAliasAttributeCollision))]
        [TestCase(typeof(ReadAliasAttributeElementCollision))]
        [TestCase(typeof(ReadAliasElementAttributeCollision))]
        public void Deserialize_AliasConflictsWithCanonicalMember_Throws(Type type)
        {
            GameSerializer serializer = new GameSerializer(type);

            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(serializer, $"<{type.Name}/>")
            );
        }

        [Test]
        public void Deserialize_AmbiguousTypeAlias_Throws()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasContainer));

            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<ReadAliasContainer><Items><AmbiguousReadAlias/></Items></ReadAliasContainer>"
                )
            );
        }

        [Test]
        public void Deserialize_TypeAliasWithNarrowItemType_ResolvesCompatibleType()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasTypedContainer));
            ReadAliasTypedContainer item = (ReadAliasTypedContainer)DeserializeFromString(
                serializer,
                "<ReadAliasTypedContainer><Items><AmbiguousReadAlias><Name>item</Name></AmbiguousReadAlias></Items></ReadAliasTypedContainer>"
            );

            Assert.AreEqual("item", item.Items.Single().Name);
        }

        [Test]
        public void Deserialize_AmbiguousIncludedTypeAlias_Throws()
        {
            GameSerializer serializer = new GameSerializer(
                typeof(ReadAliasAmbiguousIncludeContainer)
            );

            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<ReadAliasAmbiguousIncludeContainer><AmbiguousReadAlias/></ReadAliasAmbiguousIncludeContainer>"
                )
            );
        }

        [Test]
        public void Deserialize_IncludedTypeAliasAndCanonicalForOneMember_Throws()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasIncludeContainer));

            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<ReadAliasIncludeContainer><ReadAliasItem/><LegacyAliasItem/></ReadAliasIncludeContainer>"
                )
            );
        }

        [Test]
        public void Deserialize_MultipleMemberAliasesForOneValue_Throws()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));

            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<ReadAliasItem><CurrentValue>1</CurrentValue><LegacyValue>2</LegacyValue></ReadAliasItem>"
                )
            );
        }

        [Test]
        public void Deserialize_MultipleAttributeAliasesForOneValue_Throws()
        {
            GameSerializer serializer = new GameSerializer(typeof(ReadAliasItem));

            Assert.Throws<InvalidOperationException>(() =>
                DeserializeFromString(
                    serializer,
                    "<ReadAliasItem CurrentID=\"one\" LegacyID=\"two\"/>"
                )
            );
        }

        /// <summary>
        /// Loads an XML string into a document.
        /// </summary>
        /// <param name="xml">The XML content to load.</param>
        /// <returns>The loaded document.</returns>
        private static XmlDocument LoadDocument(string xml)
        {
            XmlDocument document = new XmlDocument();
            document.LoadXml(xml);
            return document;
        }

        /// <summary>
        /// Builds simple item schema.
        /// </summary>
        /// <returns>The constructed simple item schema.</returns>
        private static XmlSchemaSet BuildSimpleItemSchema()
        {
            string schemaXml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>
<xs:schema xmlns:xs=""http://www.w3.org/2001/XMLSchema"">
  <xs:element name=""SimpleItem"">
    <xs:complexType>
      <xs:sequence>
        <xs:element name=""Name"" type=""xs:string"" minOccurs=""0""/>
        <xs:element name=""Value"" minOccurs=""0"">
          <xs:simpleType>
            <xs:restriction base=""xs:integer"">
              <xs:minInclusive value=""1""/>
            </xs:restriction>
          </xs:simpleType>
        </xs:element>
        <xs:element name=""EnumValue"" type=""xs:string"" minOccurs=""0""/>
        <xs:element name=""PublicVariable"" type=""xs:string"" minOccurs=""0""/>
        <xs:element name=""IgnoredPublicVariable"" type=""xs:string"" minOccurs=""0""/>
      </xs:sequence>
      <xs:attribute name=""AttributeVariable"" type=""xs:string""/>
    </xs:complexType>
  </xs:element>
</xs:schema>";
            XmlSchemaSet schemas = new XmlSchemaSet();
            schemas.Add(null, XmlReader.Create(new StringReader(schemaXml)));
            return schemas;
        }

        /// <summary>
        /// Serializes to string.
        /// </summary>
        /// <param name="serializer">The serializer.</param>
        /// <param name="obj">The obj.</param>
        /// <returns>The result of serialize to string.</returns>
        private string SerializeToString(GameSerializer serializer, object obj)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                serializer.Serialize(stream, obj);
                stream.Seek(0, SeekOrigin.Begin);

                using (StreamReader reader = new StreamReader(stream))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        /// <summary>
        /// Deserializes from string.
        /// </summary>
        /// <param name="serializer">The serializer.</param>
        /// <param name="xml">The xml.</param>
        /// <returns>The result of deserialize from string.</returns>
        private object DeserializeFromString(GameSerializer serializer, string xml)
        {
            using (MemoryStream stream = new MemoryStream())
            using (StreamWriter writer = new StreamWriter(stream))
            {
                writer.Write(xml);
                writer.Flush();
                stream.Seek(0, SeekOrigin.Begin);

                return serializer.Deserialize(stream);
            }
        }
    }
} // namespace Rebellion.Tests.Util.Serialization
