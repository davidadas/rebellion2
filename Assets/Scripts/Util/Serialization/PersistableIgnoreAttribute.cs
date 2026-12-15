using System;

namespace Rebellion.Util.Serialization
{
    /// <summary>
    /// Excludes a member from written game XML and, optionally, from reading.
    /// </summary>
    [AttributeUsage(
        AttributeTargets.Field | AttributeTargets.Property,
        Inherited = false,
        AllowMultiple = false
    )]
    public class PersistableIgnoreAttribute : Attribute
    {
        /// <summary>
        /// Also excludes the member from the XML read map when it is derived from persisted state.
        /// </summary>
        public bool OnRead { get; set; }
    }
}
