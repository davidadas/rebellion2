using System.Collections.Generic;

namespace Rebellion.SceneGraph
{
    /// <summary>
    /// Identifies campaign objects that can hold persistent, mod-scoped values.
    /// </summary>
    public interface IModDataOwner
    {
        internal SortedDictionary<string, string> ModData { get; set; }
    }
}
