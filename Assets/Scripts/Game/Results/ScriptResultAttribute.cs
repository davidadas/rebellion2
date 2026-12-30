using System;
using UnityEngine.Scripting;

namespace Rebellion.Game.Results
{
    /// <summary>
    /// Opts a result into authored events under a permanent XML name.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    internal sealed class ScriptResultAttribute : PreserveAttribute
    {
        internal string Name { get; }

        /// <summary>
        /// Names the result contract.
        /// </summary>
        /// <param name="name">Stable XML element name.</param>
        public ScriptResultAttribute(string name) => Name = name;
    }

    /// <summary>
    /// Exposes a result property or a typed projection to the binding and filter catalogs.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class ScriptFieldAttribute : PreserveAttribute
    {
        internal string Argument { get; }
        internal string Filter { get; }
        public bool RankLabel { get; set; }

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
}
