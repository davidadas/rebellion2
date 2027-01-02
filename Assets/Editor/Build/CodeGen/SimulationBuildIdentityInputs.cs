using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>
/// Defines the input files and normalized digest shared by compilation and editor invalidation.
/// </summary>
public static class SimulationBuildIdentityInputs
{
    public const string MetadataKey = "SimulationBuild";
    public const string SourceRoot = "Assets/Scripts";
    private const string _legacyGeneratedPath = "Assets/Scripts/AssemblyBuildIdentity.g.cs";
    private const string _manifest = "Packages/manifest.json";
    private const string _packageLock = "Packages/packages-lock.json";
    private static readonly string[] _dependencyInputs =
    {
        "Assets/Scripts/Game/Rebellion.Game.asmdef",
        "Assets/Input/InputActions.asmdef",
        "Assets/Input/PlayerInputActions.cs",
        _manifest,
        _packageLock,
        "ProjectSettings/ProjectVersion.txt",
    };

    // Unity installs these build tools according to the editor host and player target.
    private static readonly string[] _buildTools =
    {
        "com.unity.sdk.linux-arm64",
        "com.unity.sdk.linux-x86_64",
        "com.unity.sysroot.base",
        "com.unity.toolchain.linux-x86_64-linux",
        "com.unity.toolchain.macos-arm64-linux",
    };

    public static IReadOnlyList<string> DependencyInputs => _dependencyInputs;

    /// <summary>
    /// Hashes normalized source and dependency inputs independently of checkout root and line endings.
    /// </summary>
    /// <param name="projectDirectory">The project root containing the source and dependency inputs.</param>
    /// <returns>The compiled source-input digest.</returns>
    public static string ComputeIdentity(string projectDirectory)
    {
        using MemoryStream bytes = new();
        foreach (
            string input in Directory
                .GetFiles(
                    Path.Combine(projectDirectory, SourceRoot),
                    "*",
                    SearchOption.AllDirectories
                )
                .Select(path => Path.GetRelativePath(projectDirectory, path).Replace('\\', '/'))
                .Where(path =>
                    path != _legacyGeneratedPath
                    && (
                        path.EndsWith(".cs", StringComparison.Ordinal)
                        || path.EndsWith(".asmdef", StringComparison.Ordinal)
                    )
                )
                .Concat(_dependencyInputs)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
        )
        {
            string contents = File.ReadAllText(Path.Combine(projectDirectory, input));
            string normalized = input is _manifest or _packageLock
                ? NormalizePackages(contents)
                : contents.Replace("\r\n", "\n").Replace('\r', '\n');
            byte[] part = Encoding.UTF8.GetBytes(input + "\0" + normalized + "\0");
            bytes.Write(part, 0, part.Length);
        }
        bytes.Position = 0;
        using SHA256 hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty);
    }

    /// <summary>
    /// Removes host-specific build tools from Unity's manifest and resolved package list.
    /// </summary>
    /// <param name="contents">The package file before normalization.</param>
    /// <returns>The deterministic JSON input to the multiplayer build identity.</returns>
    private static string NormalizePackages(string contents)
    {
        using JsonTextReader reader = new(new StringReader(contents))
        {
            DateParseHandling = DateParseHandling.None,
        };
        JObject packages = JObject.Load(
            reader,
            new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
            }
        );
        if (reader.Read())
            throw new JsonReaderException("Unexpected data after the Unity package document.");

        if (packages["dependencies"] is JObject dependencies)
        {
            foreach (string tool in _buildTools)
                dependencies.Remove(tool);
        }
        return SortProperties(packages).ToString(Formatting.None);
    }

    /// <summary>
    /// Unity may reorder JSON properties when resolving packages. Array order remains significant.
    /// </summary>
    /// <param name="token">A value in the package document.</param>
    /// <returns>The value with object properties sorted recursively.</returns>
    private static JToken SortProperties(JToken token) =>
        token switch
        {
            JObject obj => new JObject(
                obj.Properties()
                    .OrderBy(property => property.Name, StringComparer.Ordinal)
                    .Select(property => new JProperty(
                        property.Name,
                        SortProperties(property.Value)
                    ))
            ),
            JArray array => new JArray(array.Select(SortProperties)),
            _ => token,
        };
}
