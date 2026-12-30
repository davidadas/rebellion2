using System;
using UnityEngine.Scripting;

namespace Rebellion.Game.Results
{
    /// <summary>
    /// Makes a result property available for event bindings.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class ScriptArgumentAttribute : PreserveAttribute { }
}
