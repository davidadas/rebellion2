using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace Rebellion.Modding
{
    /// <summary>
    /// Locates the same Harmony assembly for gameplay and mod compilation.
    /// </summary>
    public static class ModRuntimePaths
    {
        /// <summary>
        /// Dynamic assemblies and Harmony require the desktop Mono runtime.
        /// </summary>
#if UNITY_EDITOR || (UNITY_STANDALONE && ENABLE_MONO)
        public static bool SupportsCode => true;
#else
        public static bool SupportsCode => false;
#endif

        public static string HarmonyPath =>
            UnityEngine.Application.isEditor
                ? Path.GetFullPath(
                    Path.Combine(
                        UnityEngine.Application.dataPath,
                        "..",
                        "Tools",
                        "Modding",
                        "0Harmony.dll"
                    )
                )
                : Path.Combine(
                    UnityEngine.Application.streamingAssetsPath,
                    "Modding",
                    "0Harmony.dll"
                );
    }

    /// <summary>
    /// Installs approved gameplay code once per process. Changes require a fresh process.
    /// </summary>
    internal static class CodeModRuntime
    {
        private static readonly List<ModContext> _contexts = new();
        internal static IReadOnlyList<ModContext> Contexts => _contexts;
        internal static string Identity { get; private set; } = string.Empty;
        internal static string HarmonyDigest { get; private set; } = string.Empty;

        /// <summary>
        /// Stops an unsupported player before requesting approval or loading any code.
        /// </summary>
        /// <param name="mods">Gameplay assemblies in the selected content.</param>
        internal static void RequireCodeSupport(IReadOnlyList<CodeMod> mods)
        {
            if (mods.Count > 0 && !ModRuntimePaths.SupportsCode)
                throw new PlatformNotSupportedException(
                    "This build supports XML mods only. Disable code mods or use a desktop Mono build."
                );
        }

        /// <summary>
        /// Validates entry points before applying any patches.
        /// </summary>
        /// <param name="mods">The player-approved set in load order.</param>
        internal static void Start(IReadOnlyList<CodeMod> mods)
        {
            if (mods.Count == 0)
                return;
            if (_contexts.Count != 0)
                throw new InvalidOperationException("Restart the game to change code mods.");
            RequireCodeSupport(mods);
            using var sha = SHA256.Create();
            using var harmony = File.OpenRead(ModRuntimePaths.HarmonyPath);
            string digest = BitConverter.ToString(sha.ComputeHash(harmony)).Replace("-", "");
            _contexts.AddRange(Load(mods));
            HarmonyDigest = digest;
            Identity = CodeMod.Identity(mods);
        }

        /// <summary>
        /// Loads approved assemblies and initializes their entry points before campaign binding.
        /// </summary>
        /// <param name="mods">The approved code in load order.</param>
        /// <returns>The initialized contexts in the same order.</returns>
        internal static IReadOnlyList<ModContext> Load(IReadOnlyList<CodeMod> mods)
        {
            Type harmony = Assembly
                .LoadFrom(ModRuntimePaths.HarmonyPath)
                .GetType("HarmonyLib.Harmony", true);
            var patchAll =
                harmony.GetMethod("PatchAll", new[] { typeof(Assembly) })
                ?? throw new MissingMethodException("Harmony.PatchAll");
            var pending = new List<(ModContext Context, Type Entry)>();
            var names = new HashSet<string>(
                AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name),
                StringComparer.OrdinalIgnoreCase
            );
            foreach (CodeMod mod in mods)
            {
                try
                {
                    Assembly assembly = Assembly.Load(mod.Image);
                    if (!names.Add(assembly.GetName().Name))
                        throw new InvalidDataException("The assembly name is already loaded.");
                    Type entry = ModEntryPoint.Find(assembly);
                    pending.Add((new ModContext(mod.Manifest), entry));
                }
                catch (Exception error)
                {
                    throw new InvalidDataException(
                        $"Cannot load {mod.Manifest.ID}. {error.GetBaseException().Message}"
                    );
                }
            }
            foreach (var mod in pending)
            {
                try
                {
                    mod.Context.Initialize((GameMod)Activator.CreateInstance(mod.Entry));
                }
                catch (Exception error)
                {
                    throw new InvalidDataException(
                        $"Cannot initialize {mod.Context.ID}. {error.GetBaseException().Message}",
                        error
                    );
                }
            }

            var unpatch =
                harmony.GetMethod("UnpatchAll", new[] { typeof(string) })
                ?? throw new MissingMethodException("Harmony.UnpatchAll");
            var applied = new Stack<(object Patcher, string Owner)>();
            foreach (var mod in pending)
            {
                try
                {
                    string owner = "rebellion2." + mod.Context.ID;
                    object patcher = Activator.CreateInstance(harmony, owner);
                    applied.Push((patcher, owner));
                    patchAll.Invoke(patcher, new object[] { mod.Entry.Assembly });
                }
                catch (Exception error)
                {
                    foreach (var item in applied)
                    {
                        try
                        {
                            unpatch.Invoke(item.Patcher, new object[] { item.Owner });
                        }
                        catch (Exception cleanup)
                        {
                            Rebellion.Util.Logging.GameLogger.LogException(cleanup);
                        }
                    }
                    throw new InvalidDataException(
                        $"Cannot patch {mod.Context.ID}. {error.GetBaseException().Message}",
                        error
                    );
                }
            }
            return pending.Select(mod => mod.Context).ToArray();
        }
    }
}
