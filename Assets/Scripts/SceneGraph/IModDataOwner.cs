using System.Collections.Generic;

namespace Rebellion.SceneGraph
{
    /// <summary>
    /// Identifies campaign objects that can hold persistent, mod-scoped values.
    /// </summary>
    public interface IModDataOwner
    {
        internal Dictionary<string, string> ModData { get; set; }
    }
}
