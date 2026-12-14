#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Rebellion.Util.IO
{
    /// <summary>
    /// Validates the source and copied configuration required by an Epic Online Services player build.
    /// </summary>
    public static class EosBuildConfiguration
    {
        public const string ProductFileName = "eos_product_config.json";
        private static readonly Regex _preProductionSandboxIdPattern = new(
            "^p-[a-zA-Z0-9]{30}$",
            RegexOptions.CultureInvariant
        );

        /// <summary>
        /// Validates the project configuration required by a desktop build target.
        /// </summary>
        /// <param name="target">The desktop platform being built.</param>
        public static void ValidateSource(BuildTarget target)
        {
            Validate(
                Path.Combine(UnityEngine.Application.streamingAssetsPath, "EOS"),
                GetPlatformConfigurationFileName(target)
            );
        }

        /// <summary>
        /// Requires usable shared product configuration and selected platform configuration.
        /// </summary>
        /// <param name="directory">The directory containing the EOS configuration.</param>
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

            JObject product = ReadConfiguration(Path.Combine(directory, ProductFileName));
            JObject platform = ReadConfiguration(Path.Combine(directory, platformFileName));
            List<string> problems = new();
            ValidateProduct(product, problems);
            ValidateEffectivePlatform(product, platform, problems);
            if (problems.Count > 0)
                throw new InvalidDataException(
                    "EOS build configuration is invalid in '"
                        + Path.GetFullPath(directory)
                        + "': "
                        + string.Join(", ", problems)
                        + "."
                );
        }

        /// <summary>
        /// Validates the configuration copied into a completed desktop player.
        /// </summary>
        /// <param name="target">The desktop platform that was built.</param>
        /// <param name="outputPath">The completed player artifact path.</param>
        public static void ValidateBuiltPlayer(BuildTarget target, string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException(
                    "A player output path is required.",
                    nameof(outputPath)
                );

            string dataDirectory =
                target == BuildTarget.StandaloneOSX
                    ? Path.Combine(outputPath, "Contents", "Resources", "Data")
                    : Path.Combine(
                        Path.GetDirectoryName(outputPath) ?? string.Empty,
                        Path.GetFileNameWithoutExtension(outputPath) + "_Data"
                    );
            Validate(
                Path.Combine(dataDirectory, "StreamingAssets", "EOS"),
                GetPlatformConfigurationFileName(target)
            );
        }

        /// <summary>
        /// Returns the EOS configuration file required by a desktop build target.
        /// </summary>
        /// <param name="target">The desktop platform being built.</param>
        /// <returns>The platform configuration file name.</returns>
        internal static string GetPlatformConfigurationFileName(BuildTarget target)
        {
            return target switch
            {
                BuildTarget.StandaloneWindows => "eos_windows_config.json",
                BuildTarget.StandaloneWindows64 => "eos_windows_config.json",
                BuildTarget.StandaloneLinux64 => "eos_linux_config.json",
                BuildTarget.StandaloneOSX => "eos_macos_config.json",
                _ => throw new InvalidOperationException(
                    $"EOS player builds do not support target '{target}'."
                ),
            };
        }

        /// <summary>
        /// Reads one required JSON configuration object with an actionable failure.
        /// </summary>
        /// <param name="path">The configuration file path.</param>
        /// <returns>The parsed configuration object.</returns>
        private static JObject ReadConfiguration(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException(
                    "Required EOS build configuration was not found.",
                    path
                );

            string contents;
            try
            {
                contents = File.ReadAllText(path);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException(
                    $"Required EOS build configuration could not be read: {Path.GetFullPath(path)}.",
                    exception
                );
            }

            if (string.IsNullOrWhiteSpace(contents))
                throw new InvalidDataException(
                    $"Required EOS build configuration is empty: {Path.GetFullPath(path)}."
                );

            try
            {
                return JObject.Parse(contents);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Required EOS build configuration is not a JSON object: {Path.GetFullPath(path)}.",
                    exception
                );
            }
        }

        /// <summary>
        /// Validates product values consumed during EOS initialization.
        /// </summary>
        /// <param name="product">The parsed product configuration.</param>
        /// <param name="problems">Receives invalid field descriptions.</param>
        private static void ValidateProduct(JObject product, ICollection<string> problems)
        {
            if (string.IsNullOrEmpty(GetString(product, "ProductName")))
                problems.Add($"{ProductFileName} ProductName is missing");
            if (!IsNonEmptyGuid(GetString(product, "ProductId")))
                problems.Add($"{ProductFileName} ProductId is invalid");
            if (string.IsNullOrEmpty(GetString(product, "ProductVersion")))
                problems.Add($"{ProductFileName} ProductVersion is missing");
        }

        /// <summary>
        /// Validates the effective deployment and credentials after product fallbacks are applied.
        /// </summary>
        /// <param name="product">The parsed product configuration.</param>
        /// <param name="platform">The parsed platform configuration.</param>
        /// <param name="problems">Receives invalid field descriptions.</param>
        private static void ValidateEffectivePlatform(
            JObject product,
            JObject platform,
            ICollection<string> problems
        )
        {
            JObject deployment = platform["deployment"] as JObject;
            if (!IsCompleteDeployment(deployment))
                deployment = FindCompleteNamedValue(
                    product.SelectToken("Environments.Deployments"),
                    IsCompleteDeployment
                );
            if (!IsCompleteDeployment(deployment))
                problems.Add("no complete deployment is configured");

            JObject credentials = platform["clientCredentials"] as JObject;
            if (!IsCompleteCredentials(credentials))
                credentials = FindCompleteNamedValue(product["Clients"], IsCompleteCredentials);
            if (!IsCompleteCredentials(credentials))
                problems.Add("no complete client credentials are configured");
        }

        /// <summary>
        /// Finds the first complete value in a named configuration collection.
        /// </summary>
        /// <param name="collection">The named-value array.</param>
        /// <param name="isComplete">Determines whether a value is complete.</param>
        /// <returns>The first complete value, or null when none exists.</returns>
        private static JObject FindCompleteNamedValue(
            JToken collection,
            Func<JObject, bool> isComplete
        )
        {
            if (collection is not JArray values)
                return null;

            foreach (JToken item in values)
            {
                JObject value = (item as JObject)?["Value"] as JObject;
                if (isComplete(value))
                    return value;
            }
            return null;
        }

        /// <summary>
        /// Determines whether a deployment contains identifiers accepted by EOS configuration.
        /// </summary>
        /// <param name="deployment">The deployment object.</param>
        /// <returns>True when both identifiers are valid.</returns>
        private static bool IsCompleteDeployment(JObject deployment)
        {
            JObject sandbox = deployment?["SandboxId"] as JObject;
            string sandboxId = GetString(sandbox, "Value");
            return IsValidSandboxId(sandboxId)
                && IsNonEmptyGuid(GetString(deployment, "DeploymentId"));
        }

        /// <summary>
        /// Determines whether client credentials contain both values consumed by EOS.
        /// </summary>
        /// <param name="credentials">The client-credentials object.</param>
        /// <returns>True when both values are present.</returns>
        private static bool IsCompleteCredentials(JObject credentials)
        {
            return !string.IsNullOrWhiteSpace(GetString(credentials, "ClientId"))
                && !string.IsNullOrWhiteSpace(GetString(credentials, "ClientSecret"));
        }

        /// <summary>
        /// Returns a string property without coercing malformed JSON values.
        /// </summary>
        /// <param name="configuration">The object containing the property.</param>
        /// <param name="propertyName">The property to read.</param>
        /// <returns>The string value, or null when the property is absent or has another type.</returns>
        private static string GetString(JObject configuration, string propertyName)
        {
            return configuration?[propertyName] is JValue { Type: JTokenType.String } value
                ? value.Value<string>()
                : null;
        }

        /// <summary>
        /// Determines whether a sandbox identifier has a supported production or preproduction shape.
        /// </summary>
        /// <param name="value">The sandbox identifier.</param>
        /// <returns>True when the identifier is accepted.</returns>
        private static bool IsValidSandboxId(string value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && (Guid.TryParse(value, out _) || _preProductionSandboxIdPattern.IsMatch(value));
        }

        /// <summary>
        /// Determines whether text contains a nonempty GUID.
        /// </summary>
        /// <param name="value">The GUID text.</param>
        /// <returns>True when the text is a nonempty GUID.</returns>
        private static bool IsNonEmptyGuid(string value)
        {
            return Guid.TryParse(value, out Guid parsed) && parsed != Guid.Empty;
        }
    }
}
#endif
