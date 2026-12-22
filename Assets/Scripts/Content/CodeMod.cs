using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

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
