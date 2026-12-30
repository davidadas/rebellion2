using System;
using System.Diagnostics;

namespace Rebellion.Game.Results
{
    /// <summary>
    /// Opts a result into authored events under a permanent XML name. The generator reads
    /// these annotations from source, so player builds need no attribute discovery.
    /// </summary>
    [Conditional("GENERATE_SCRIPT_CONTRACTS")]
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    internal sealed class ScriptResultAttribute : Attribute
    {
        internal string Name { get; }
        public bool Predicate { get; set; }

        /// <summary>
        /// Names the result contract.
        /// </summary>
        /// <param name="name">Stable XML element name.</param>
        public ScriptResultAttribute(string name) => Name = name;
    }

    /// <summary>
    /// Exposes a result property or a typed projection to the binding and filter catalogs.
    /// </summary>
    [Conditional("GENERATE_SCRIPT_CONTRACTS")]
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Method)]
    internal sealed class ScriptFieldAttribute : Attribute
    {
        internal string Argument { get; }
        internal string Filter { get; }

        /// <summary>
        /// Declares the external names independently of the C# member name.
        /// </summary>
        /// <param name="argument">Binding name, or null for a filter-only field.</param>
        /// <param name="filter">Optional XML filter name. Node references use an InstanceID filter.</param>
        public ScriptFieldAttribute(string argument, string filter = null)
        {
            Argument = argument;
            Filter = filter;
        }
    }

    /// <summary>
    /// Declares a filter evaluated by a result-specific predicate.
    /// </summary>
    [Conditional("GENERATE_SCRIPT_CONTRACTS")]
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    internal sealed class ScriptFilterAttribute : Attribute
    {
        internal string Name { get; }
        internal Type FilterType { get; }

        /// <summary>
        /// Describes the serialized predicate input.
        /// </summary>
        /// <param name="name">XML field name.</param>
        /// <param name="type">Filter type.</param>
        public ScriptFilterAttribute(string name, Type type)
        {
            Name = name;
            FilterType = type;
        }
    }
}
