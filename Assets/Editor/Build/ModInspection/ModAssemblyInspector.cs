using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace Rebellion.Modding
{
    /// <summary>
    /// Reads a new metadata image on each validation, including rebuilds with the same assembly name.
    /// </summary>
    internal sealed class ModAssemblyInspector : IModAssemblyInspector
    {
        /// <summary>
        /// Checks exported types without loading the mod or probing for its dependencies.
        /// </summary>
        /// <param name="file">The staged gameplay DLL.</param>
        public void Validate(string file)
        {
            try
            {
                using ModuleDefinition module = ModuleDefinition.ReadModule(file);
                ModEntryPoint.RequireOne(
                    module
                        .GetTypes()
                        .Where(type => !type.IsAbstract && IsVisible(type) && ImplementsMod(type)),
                    type =>
                        type.IsClass
                        && !type.IsValueType
                        && !type.HasGenericParameters
                        && type.Methods.Any(method =>
                            method.IsConstructor
                            && method.IsPublic
                            && !method.IsStatic
                            && !method.HasParameters
                        )
                );
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception error)
            {
                throw new InvalidDataException(
                    $"Cannot read gameplay DLL '{Path.GetFileName(file)}'. {error.Message}",
                    error
                );
            }
        }

        /// <summary>
        /// A public nested type is exported only when all declaring types are public.
        /// </summary>
        /// <param name="type">The candidate entry point.</param>
        /// <returns>Whether the candidate is publicly accessible.</returns>
        private static bool IsVisible(TypeDefinition type)
        {
            while (type.IsNestedPublic)
                type = type.DeclaringType;
            return type.IsPublic;
        }

        /// <summary>
        /// Follows local base classes and inherited interfaces to the game's contract.
        /// A gameplay mod consists of one DLL, so external files never need to be resolved.
        /// </summary>
        /// <param name="type">A concrete exported type.</param>
        /// <returns>Whether the type implements the gameplay interface from the game assembly.</returns>
        private static bool ImplementsMod(TypeDefinition type)
        {
            Stack<TypeReference> pending = new();
            HashSet<TypeDefinition> seen = new();
            pending.Push(type);
            while (pending.Count > 0)
            {
                TypeReference candidate = pending.Pop().GetElementType();
                if (candidate.Scope is AssemblyNameReference assembly)
                {
                    if (
                        candidate.FullName == typeof(IGameMod).FullName
                        && assembly.Name == typeof(IGameMod).Assembly.GetName().Name
                    )
                        return true;
                    continue;
                }
                if (candidate.Scope != type.Module)
                    continue;
                TypeDefinition local =
                    candidate as TypeDefinition ?? type.Module.GetType(candidate.FullName);
                if (local == null || !seen.Add(local))
                    continue;
                if (local.BaseType != null)
                    pending.Push(local.BaseType);
                foreach (InterfaceImplementation implemented in local.Interfaces)
                    pending.Push(implemented.InterfaceType);
            }
            return false;
        }
    }
}
