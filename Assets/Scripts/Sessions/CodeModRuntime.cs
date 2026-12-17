using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Rebellion.Gameplay;

namespace Rebellion.Modding
{
    /// <summary>
    /// One inspected assembly. The bytes approved by the player are the bytes loaded.
    /// </summary>
    internal sealed class CodeMod
    {
        internal ContentModDefinition Manifest { get; }
        internal byte[] Image { get; }
        internal string Digest { get; }

        /// <summary>
        /// Reads the gameplay assembly once for admission and startup.
        /// </summary>
        /// <param name="manifest">The resolved gameplay layer.</param>
        /// <param name="file">The selected assembly file.</param>
        internal CodeMod(ContentModDefinition manifest, string file)
        {
            if (manifest.ClientOnly)
                throw new InvalidDataException(
                    $"Client-only mod {manifest.ID} cannot include code."
                );
            Manifest = manifest;
            Image = File.ReadAllBytes(file);
            using var sha = SHA256.Create();
            Digest = BitConverter.ToString(sha.ComputeHash(Image)).Replace("-", "");
        }

        /// <summary>
        /// Discovers one assembly per enabled mod in the resolved load order.
        /// </summary>
        /// <param name="resolver">The verified content selection.</param>
        /// <returns>The ordered code layers.</returns>
        internal static List<CodeMod> Read(ContentFileResolver resolver)
        {
            List<CodeMod> mods = new();
            for (int i = 0; i < resolver.Mods.Count; i++)
            {
                string directory = resolver.GetAssemblyDirectory(i);
                if (!Directory.Exists(directory))
                    continue;
                string[] files = Directory
                    .GetFiles(directory)
                    .Where(file =>
                        string.Equals(
                            Path.GetExtension(file),
                            ".dll",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    .ToArray();
                if (files.Length > 1)
                    throw new InvalidDataException(
                        $"Mod {resolver.Mods[i].ID} must supply a single gameplay DLL. Harmony is supplied by the game."
                    );
                if (files.Length == 1)
                    mods.Add(new CodeMod(resolver.Mods[i], files[0]));
            }
            return mods;
        }

        /// <summary>
        /// Identifies the ordered manifests and exact executable bytes.
        /// </summary>
        /// <param name="mods">The enabled code layers.</param>
        /// <returns>The code identity, empty for content-only selections.</returns>
        internal static string Identity(IReadOnlyList<CodeMod> mods)
        {
            if (mods.Count == 0)
                return string.Empty;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(ModContext.ApiVersion);
            foreach (var mod in mods)
            {
                writer.Write(mod.Manifest.ID);
                writer.Write(mod.Manifest.Version);
                writer.Write(mod.Digest);
            }
            writer.Flush();
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", "");
        }
    }

    /// <summary>
    /// Locates the same Harmony assembly for gameplay and mod compilation.
    /// </summary>
    public static class ModRuntimePaths
    {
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
        private static readonly List<ModContext> contexts = new();
        internal static string Identity { get; private set; } = string.Empty;

        /// <summary>
        /// Validates entry points before applying any patches.
        /// </summary>
        /// <param name="mods">The player-approved set in load order.</param>
        internal static void Start(IReadOnlyList<CodeMod> mods)
        {
            if (mods.Count == 0)
                return;
            if (contexts.Count != 0)
                throw new InvalidOperationException("Restart the game to change code mods.");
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
                    Type[] entries = assembly
                        .GetExportedTypes()
                        .Where(t => typeof(IGameMod).IsAssignableFrom(t) && !t.IsAbstract)
                        .ToArray();
                    if (entries.Length != 1 || entries[0].GetConstructor(Type.EmptyTypes) == null)
                        throw new InvalidDataException(
                            "Expected one public IGameMod class with a public parameterless constructor."
                        );
                    if (
                        entries[0].GetCustomAttribute<ModApiAttribute>()?.Version
                        != ModContext.ApiVersion
                    )
                        throw new InvalidDataException(
                            $"Requires a mod built for API {ModContext.ApiVersion}."
                        );
                    pending.Add((new ModContext(mod.Manifest), entries[0]));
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
                    ((IGameMod)Activator.CreateInstance(mod.Entry)).Initialize(mod.Context);
                    object patcher = Activator.CreateInstance(
                        harmony,
                        "rebellion2." + mod.Context.ID
                    );
                    patchAll.Invoke(patcher, new object[] { mod.Entry.Assembly });
                    contexts.Add(mod.Context);
                }
                catch (Exception error)
                {
                    throw new InvalidDataException(
                        $"Cannot start {mod.Context.ID}. {error.Message} {error.GetBaseException().Message}"
                    );
                }
            }
            Identity = CodeMod.Identity(mods);
        }

        /// <summary>
        /// Attaches mod handlers to each new or restored campaign.
        /// </summary>
        /// <param name="session">The campaign session.</param>
        /// <param name="disconnect">Subscription cleanup managed by the session.</param>
        internal static void Connect(GameSession session, List<Action> disconnect)
        {
            foreach (ModContext context in contexts)
                context.Connect(session, disconnect);
        }
    }
}
