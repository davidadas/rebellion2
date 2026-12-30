using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Rebellion.Util.Logging;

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
        /// <param name="excluded">During startup recovery, records unusable mods instead of failing the selection.</param>
        /// <param name="approved">During recovery, checks consent before reserving an assembly name.</param>
        /// <returns>The ordered code layers.</returns>
        internal static List<CodeMod> Read(
            ContentFileResolver resolver,
            ISet<string> excluded = null,
            Func<CodeMod, bool> approved = null
        )
        {
            List<CodeMod> mods = new();
            HashSet<string> installed = null;
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < resolver.Mods.Count; i++)
            {
                var manifest = resolver.Mods[i];
                if (
                    excluded != null
                    && manifest.Requires.Any(required => excluded.Contains(required.ID))
                )
                {
                    excluded.Add(manifest.ID);
                    continue;
                }
                string directory = resolver.GetAssemblyDirectory(i);
                if (directory == null)
                    continue;
                try
                {
                    string file = FindAssembly(directory);
                    if (file == null)
                    {
                        installed ??= ContentInstallationRegistry.GetInstalledAssemblyDirectories(
                            resolver.ContentRootPath
                        );
                        if (installed.Contains(directory))
                            throw new InvalidDataException(
                                $"The installed gameplay DLL for '{manifest.ID}' is missing. Reinstall this mod."
                            );
                        continue;
                    }
                    // Inspect metadata without loading or executing unapproved code.
                    var mod = new CodeMod(manifest, file);
                    if (excluded != null && approved?.Invoke(mod) == false)
                    {
                        excluded.Add(manifest.ID);
                        continue;
                    }
                    string name = AssemblyName.GetAssemblyName(file).Name;
                    if (!names.TryAdd(name, manifest.ID))
                        throw new InvalidDataException(
                            $"Mods '{names[name]}' and '{manifest.ID}' use the same assembly '{name}'. Enable only one."
                        );
                    mods.Add(mod);
                }
                catch (Exception error)
                    when (error
                            is InvalidDataException
                                or IOException
                                or BadImageFormatException
                                or UnauthorizedAccessException
                    )
                {
                    if (excluded == null)
                        throw new InvalidDataException(
                            $"Cannot use mod '{manifest.ID}'. {error.Message}",
                            error
                        );
                    excluded.Add(manifest.ID);
                    GameLogger.Warning($"Disabling mod '{manifest.ID}': {error.Message}");
                }
            }
            return mods;
        }

        /// <summary>
        /// Finds the sole gameplay assembly, treating any additional DLL as an ambiguous release.
        /// </summary>
        /// <param name="directory">The selected mod's assembly folder.</param>
        /// <returns>The gameplay DLL path, or null when no DLL is present.</returns>
        private static string FindAssembly(string directory)
        {
            if (!Directory.Exists(directory))
                return null;
            string candidate = null;
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (!Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (candidate != null)
                    throw new InvalidDataException(
                        "Supply a single gameplay DLL. Harmony is supplied by the game."
                    );
                candidate = file;
            }
            return candidate;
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
}
