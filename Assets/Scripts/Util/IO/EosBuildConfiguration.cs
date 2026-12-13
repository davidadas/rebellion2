#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;

namespace Rebellion.Util.IO
{
    /// <summary>
    /// Validates the machine-local configuration required by an Epic Online Services player build.
    /// </summary>
    public static class EosBuildConfiguration
    {
        public const string ProductFileName = "eos_product_config.json";

        /// <summary>
        /// Requires the shared product configuration and the selected platform configuration.
        /// </summary>
        /// <param name="directory">The directory containing the local EOS configuration.</param>
        /// <param name="platformFileName">The configuration file required by the build target.</param>
        public static void Validate(string directory, string platformFileName)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException(
                    "A configuration directory is required.",
                    nameof(directory)
                );
            if (string.IsNullOrWhiteSpace(platformFileName))
                throw new ArgumentException(
                    "A platform configuration file is required.",
                    nameof(platformFileName)
                );

            string[] missingFiles = new[] { ProductFileName, platformFileName }
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(fileName => IsMissingOrEmpty(Path.Combine(directory, fileName)))
                .ToArray();
            if (missingFiles.Length == 0)
                return;

            throw new FileNotFoundException(
                "EOS build configuration is incomplete. Missing or empty files in '"
                    + Path.GetFullPath(directory)
                    + "': "
                    + string.Join(", ", missingFiles)
                    + ". Install the local EOS product and platform configuration before building."
            );
        }

        /// <summary>
        /// Determines whether a required configuration file cannot supply any configuration.
        /// </summary>
        /// <param name="path">The required configuration file path.</param>
        /// <returns>True when the file is absent or contains only whitespace.</returns>
        private static bool IsMissingOrEmpty(string path)
        {
            return !File.Exists(path) || string.IsNullOrWhiteSpace(File.ReadAllText(path));
        }
    }
}
#endif
