using System;
using System.Collections.Generic;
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
            return RequireOne(
                assembly
                    .GetExportedTypes()
                    .Where(t => !t.IsAbstract && contract.IsAssignableFrom(t)),
                type =>
                    type.IsClass
                    && !type.ContainsGenericParameters
                    && type.GetConstructor(Type.EmptyTypes) != null
            );
        }

        /// <summary>
        /// Enforces one entry point for both the editor's metadata reader and the approved assembly.
        /// </summary>
        /// <typeparam name="T">The type representation used by the reader.</typeparam>
        /// <param name="candidates">Public, non-abstract implementations of the mod interface.</param>
        /// <param name="constructible">Checks for a closed class with a public default constructor.</param>
        /// <returns>The only eligible implementation.</returns>
        internal static T RequireOne<T>(IEnumerable<T> candidates, Func<T, bool> constructible)
        {
            T[] entries = candidates.Take(2).ToArray();
            if (entries.Length != 1 || !constructible(entries[0]))
                throw new InvalidDataException(
                    "Expected one public IGameMod class with a public parameterless constructor."
                );
            return entries[0];
        }
    }
}
