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
                        .Where(type => !type.IsAbstract && IsVisible(type) && IsGameMod(type)),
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
        /// Follows local base classes to the game's mod entry point.
        /// A gameplay mod consists of one DLL, so external files never need to be resolved.
        /// </summary>
        /// <param name="type">A concrete exported type.</param>
        /// <returns>Whether the type derives from GameMod in the game assembly.</returns>
        private static bool IsGameMod(TypeDefinition type)
        {
            HashSet<TypeDefinition> seen = new();
            while (type?.BaseType != null && seen.Add(type))
            {
                TypeReference candidate = type.BaseType.GetElementType();
                if (candidate.Scope is AssemblyNameReference assembly)
                    return candidate.FullName == typeof(GameMod).FullName
                        && assembly.Name == typeof(GameMod).Assembly.GetName().Name;
                if (candidate.Scope != type.Module)
                    return false;
                type = candidate as TypeDefinition ?? type.Module.GetType(candidate.FullName);
            }
            return false;
        }
    }
}
