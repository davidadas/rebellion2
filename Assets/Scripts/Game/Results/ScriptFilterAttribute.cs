using System;
using UnityEngine.Scripting;

namespace Rebellion.Game.Results
{
    /// <summary>
    /// Allows an event to match a result property or a campaign-dependent value.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Method)]
    internal sealed class ScriptFilterAttribute : PreserveAttribute { }
}
