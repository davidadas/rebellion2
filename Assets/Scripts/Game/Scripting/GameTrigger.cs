using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Rebellion.Game.Results;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Scripting
{
    /// <summary>
    /// An XML subscription to one exposed simulation result.
    /// </summary>
    [PersistableObject]
    public sealed class GameTrigger : IXmlAttributeRecord
    {
        [PersistableIgnore]
        internal ResultContract Contract { get; private set; }

        [PersistableIgnore]
        internal Type ResultType => Contract.ResultType;

        [PersistableIgnore]
        internal Dictionary<string, object> Filters { get; } = new();

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
        public MissionParticipantFilter Participants { get; set; }
        public List<GameBinding> Bindings { get; set; } = new List<GameBinding>();

        string IXmlAttributeRecord.ElementName
        {
            get => Contract.Name;
            set =>
                Contract = ResultContract.TryResolve(value, out var contract)
                    ? contract
                    : throw new InvalidOperationException($"Unknown result '{value}'.");
        }
        IEnumerable<KeyValuePair<string, object>> IXmlAttributeRecord.Attributes => ActiveFilters;

        [PersistableIgnore]
        internal IEnumerable<KeyValuePair<string, object>> ActiveFilters =>
            Filters.Where(pair =>
                pair.Value != null
                && !(pair.Value is string text && string.IsNullOrWhiteSpace(text))
            );

        /// <summary>
        /// Creates an empty subscription for XML deserialization.
        /// </summary>
        public GameTrigger() { }

        /// <summary>
        /// Subscribes to an exposed result.
        /// </summary>
        /// <param name="name">Published XML name.</param>
        public GameTrigger(string name) => Contract = ResultContract.All[name];

        /// <summary>
        /// Reads a typed filter for the selected result.
        /// </summary>
        /// <param name="name">Filter name.</param>
        /// <param name="value">XML value.</param>
        void IXmlAttributeRecord.ReadAttribute(string name, string value)
        {
            if (!Contract.Filters.TryGetValue(name, out var filter))
                throw new InvalidOperationException(
                    $"Unknown filter '{name}' on '{Contract.Name}'."
                );
            // XML Schema also accepts numeric booleans. Keep reading legacy True and False.
            if (filter.Type == typeof(bool) && value.Trim() is "0" or "1")
                Filters.Add(name, value.Trim() == "1");
            else
                Filters.Add(name, TypeHelper.ConvertToScalar(value, filter.Type));
        }
    }

    /// <summary>
    /// Discovers published result fields once and shares them across subscriptions.
    /// </summary>
    public sealed class ResultContract
    {
        private const BindingFlags _instanceMembers =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static IReadOnlyDictionary<string, ResultContract> All { get; } =
            typeof(GameResult)
                .Assembly.GetTypes()
                .Where(t =>
                    t.IsSubclassOf(typeof(GameResult))
                    && t.GetMembers(_instanceMembers | BindingFlags.DeclaredOnly)
                        .Any(p =>
                            p.IsDefined(typeof(ScriptArgumentAttribute), false)
                            || p.IsDefined(typeof(ScriptFilterAttribute), false)
                        )
                )
                .Select(t => new ResultContract(t))
                .ToDictionary(c => c.Name, StringComparer.Ordinal);

        private static readonly Dictionary<
            string,
            (ResultContract Contract, bool Deprecated)
        > _readNames = All
            .Values.SelectMany(contract =>
                contract
                    .ResultType.GetCustomAttributes<PersistableReadAliasAttribute>(false)
                    .Select(alias => (alias.Name, Contract: contract, alias.Deprecated))
                    .Append((Name: contract.Name, Contract: contract, Deprecated: false))
            )
            .ToDictionary(
                item => item.Name,
                item => (item.Contract, item.Deprecated),
                StringComparer.Ordinal
            );

        public string Name { get; }
        internal Type ResultType { get; }
        internal bool SupportsParticipants =>
            ResultType == typeof(MissionStartedResult)
            || ResultType == typeof(MissionCompletedResult);
        public IReadOnlyDictionary<string, Type> Arguments { get; }
        private readonly Dictionary<string, PropertyInfo> _arguments = new();
        internal Dictionary<string, (Type Type, MemberInfo Member)> Filters { get; } = new();

        /// <summary>
        /// Resolves a current subscription name or a read alias from authored XML.
        /// </summary>
        /// <param name="name">The XML element name.</param>
        /// <param name="contract">The matching result contract, if any.</param>
        /// <returns>Whether the subscription is supported.</returns>
        public static bool TryResolve(string name, out ResultContract contract)
        {
            bool found = _readNames.TryGetValue(name, out var entry);
            contract = entry.Contract;
            return found;
        }

        /// <summary>
        /// Identifies names that should warn authors and stay out of new choices.
        /// </summary>
        /// <param name="name">The XML element name.</param>
        /// <returns>Whether the name is explicitly deprecated.</returns>
        public static bool IsDeprecated(string name) =>
            _readNames.TryGetValue(name, out var entry) && entry.Deprecated;

        /// <summary>
        /// Indexes only explicitly published fields.
        /// </summary>
        /// <param name="type">Annotated simulation result type.</param>
        private ResultContract(Type type)
        {
            ResultType = type;
            const string suffix = "Result";
            if (!type.Name.EndsWith(suffix, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Published result '{type.Name}' must end in '{suffix}'."
                );
            Name = type.Name.Substring(0, type.Name.Length - suffix.Length);
            foreach (var property in type.GetProperties(_instanceMembers))
            {
                if (property.IsDefined(typeof(ScriptArgumentAttribute), false))
                    _arguments.Add(property.Name, property);
                if (!property.IsDefined(typeof(ScriptFilterAttribute), false))
                    continue;
                Type typeOfValue = property.PropertyType;
                bool entity =
                    typeof(IGameEntity).IsAssignableFrom(typeOfValue)
                    || typeof(IEnumerable<IGameEntity>).IsAssignableFrom(typeOfValue);
                Filters.Add(
                    entity ? property.Name + "InstanceID" : property.Name,
                    (entity ? typeof(string) : typeOfValue, property)
                );
            }
            foreach (var method in type.GetMethods(_instanceMembers))
            {
                if (!method.IsDefined(typeof(ScriptFilterAttribute), false))
                    continue;
                var parameters = method.GetParameters();
                if (
                    parameters.Length != 1
                    || parameters[0].ParameterType != typeof(GameConfig)
                    || method.ReturnType == typeof(void)
                )
                    throw new InvalidOperationException(
                        $"Filter '{type.Name}.{method.Name}' must take a GameConfig and return a value."
                    );
                Filters.Add(method.Name, (method.ReturnType, method));
            }
            Arguments = _arguments.ToDictionary(p => p.Key, p => p.Value.PropertyType);
        }

        /// <summary>
        /// Looks up a published binding without exposing unrelated result data.
        /// </summary>
        /// <param name="name">Argument name.</param>
        /// <returns>The property supplying the argument.</returns>
        internal PropertyInfo Argument(string name) =>
            name != null && _arguments.TryGetValue(name, out var property)
                ? property
                : throw new InvalidOperationException(
                    $"Trigger result '{ResultType.Name}' does not expose argument '{name}'."
                );
    }

    /// <summary>
    /// Identifies how a faction lost its headquarters.
    /// </summary>
    public enum HeadquartersLossOutcome
    {
        Captured,
        Neutralized,
        Destroyed,
    }

    /// <summary>
    /// Selects the participants that qualify a mission result.
    /// </summary>
    [PersistableObject(Name = "Participants")]
    public sealed class MissionParticipantFilter
    {
        [PersistableInlineCollection]
        public List<GameSelector> Selectors { get; set; } = new List<GameSelector>();
    }
}
