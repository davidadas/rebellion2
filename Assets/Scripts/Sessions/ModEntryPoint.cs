using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Rebellion.Modding
{
    /// <summary>
    /// Applies the same entry point requirements to metadata-only builds and approved runtime code.
    /// </summary>
    internal static class ModEntryPoint
    {
        /// <summary>
        /// Finds the single constructible gameplay mod in the assembly.
        /// </summary>
        /// <param name="assembly">The candidate gameplay assembly.</param>
        /// <param name="contract">The mod interface from the same reflection context.</param>
        /// <returns>The public, concrete entry point.</returns>
        internal static Type Find(Assembly assembly, Type contract)
        {
            Type[] entries = assembly
                .GetExportedTypes()
                .Where(t => !t.IsAbstract && contract.IsAssignableFrom(t))
                .ToArray();
            if (
                entries.Length != 1
                || !entries[0].IsClass
                || entries[0].ContainsGenericParameters
                || entries[0].GetConstructor(Type.EmptyTypes) == null
            )
                throw new InvalidDataException(
                    "Expected one public IGameMod class with a public parameterless constructor."
                );
            return entries[0];
        }
    }
}
