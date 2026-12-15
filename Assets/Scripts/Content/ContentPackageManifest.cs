using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

/// <summary>
/// The role of an installed or authored package.
/// </summary>
public enum ContentPackageType
{
    Unknown,
    GamePack,
    Mod,
}

/// <summary>
/// Identifies the shared package manifest and its compatible legacy forms.
/// </summary>
public static class ContentPackageManifest
{
    public static IComparer<string> VersionComparer { get; } =
        Comparer<string>.Create(CompareVersions);

    public const string FileName = "pack.xml";
    public const string RootName = "ContentPackage";
    internal const string LegacyPackRoot = "ContentPack";
    private const string _legacyModFileName = "mod.xml";
    private const string _typeAttribute = "Type";

    /// <summary>
    /// Orders numeric releases above authored labels, comparing releases numerically and labels ordinally.
    /// </summary>
    /// <param name="left">The first version.</param>
    /// <param name="right">The second version.</param>
    /// <returns>The relative version order.</returns>
    private static int CompareVersions(string left, string right)
    {
        bool leftNumeric = Version.TryParse(left, out Version first);
        bool rightNumeric = Version.TryParse(right, out Version second);
        if (leftNumeric != rightNumeric)
            return leftNumeric ? 1 : -1;
        int order = leftNumeric ? first.CompareTo(second) : 0;
        return order != 0 ? order : StringComparer.Ordinal.Compare(left, right);
    }

    /// <summary>
    /// Checks a native package identifier without changing its authored spelling or case.
    /// </summary>
    /// <param name="id">The identifier used by the package and its dependants.</param>
    public static void ValidateID(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("A package ID is required.", nameof(id));
        if (
            id.Any(character => !(char.IsLetterOrDigit(character) || character is '_' or '-'))
            || id[0] == '-'
            || id[^1] == '-'
            || id.Contains("--", StringComparison.Ordinal)
        )
            throw new ArgumentException(
                "Package IDs must use letters, digits, or underscores separated by single hyphens.",
                nameof(id)
            );
    }

    /// <summary>
    /// Checks whether a folder contains a package manifest candidate.
    /// </summary>
    /// <param name="folder">The direct package folder.</param>
    /// <returns>Whether either supported manifest filename exists.</returns>
    public static bool Exists(string folder) =>
        File.Exists(Path.Combine(folder, FileName))
        || File.Exists(Path.Combine(folder, _legacyModFileName));

    /// <summary>
    /// Identifies a supported manifest filename in an archive entry.
    /// </summary>
    /// <param name="name">The final component of the archive entry.</param>
    /// <param name="comparison">The extraction filesystem's name comparison.</param>
    /// <returns>Whether the entry can identify a native content root.</returns>
    internal static bool IsManifestFileName(ReadOnlySpan<char> name, StringComparison comparison) =>
        name.Equals(FileName.AsSpan(), comparison)
        || name.Equals(_legacyModFileName.AsSpan(), comparison);

    /// <summary>
    /// Finds the manifest owned by one package folder.
    /// </summary>
    /// <param name="folder">The direct package folder.</param>
    /// <param name="legacyPreference">The existing loader role to preserve when both legacy files are present.</param>
    /// <returns>The single package manifest path.</returns>
    public static string Find(
        string folder,
        ContentPackageType legacyPreference = ContentPackageType.Unknown
    )
    {
        string manifest = Path.Combine(folder, FileName);
        string legacyMod = Path.Combine(folder, _legacyModFileName);
        if (File.Exists(manifest))
        {
            if (File.Exists(legacyMod))
                return legacyPreference switch
                {
                    ContentPackageType.GamePack => manifest,
                    ContentPackageType.Mod => legacyMod,
                    _ => throw new InvalidDataException(
                        "Choose a folder with a single package manifest."
                    ),
                };
            return manifest;
        }
        if (File.Exists(legacyMod))
            return legacyMod;
        throw new FileNotFoundException("Package manifest not found in " + folder + ".");
    }

    /// <summary>
    /// Reads the package role declared by a manifest or its legacy root.
    /// </summary>
    /// <param name="path">The absolute manifest path.</param>
    /// <returns>The role, or unknown when the shared manifest has no recognized type.</returns>
    public static ContentPackageType ReadType(string path)
    {
        using XmlReader reader = XmlReader.Create(path);
        reader.MoveToContent();
        if (
            string.Equals(
                Path.GetFileName(path),
                _legacyModFileName,
                StringComparison.OrdinalIgnoreCase
            )
            && reader.Name != nameof(ContentModDefinition)
        )
            throw new InvalidDataException("Use pack.xml for the shared package manifest.");
        return ReadType(reader.Name, reader.GetAttribute(_typeAttribute));
    }

    /// <summary>
    /// Reads a manifest role from its root name and type attribute.
    /// </summary>
    /// <param name="root">The root element name.</param>
    /// <param name="type">The optional type attribute value.</param>
    /// <returns>The package role.</returns>
    internal static ContentPackageType ReadType(string root, string type) =>
        root switch
        {
            LegacyPackRoot => ContentPackageType.GamePack,
            nameof(ContentModDefinition) => ContentPackageType.Mod,
            RootName => type switch
            {
                nameof(ContentPackageType.GamePack) or "Era" => ContentPackageType.GamePack,
                nameof(ContentPackageType.Mod) => ContentPackageType.Mod,
                _ => ContentPackageType.Unknown,
            },
            _ => throw new InvalidDataException(
                "Unrecognized package manifest root '" + root + "'."
            ),
        };

    /// <summary>
    /// Stamps the shared root and role on a serialized package manifest.
    /// </summary>
    /// <param name="root">The serialized manifest root.</param>
    /// <param name="type">The selected package role.</param>
    public static void SetType(XElement root, ContentPackageType type)
    {
        if (type is not (ContentPackageType.GamePack or ContentPackageType.Mod))
            throw new ArgumentOutOfRangeException(nameof(type));
        root.Name = RootName;
        root.SetAttributeValue(_typeAttribute, type.ToString());
    }

    /// <summary>
    /// Makes a typed game pack readable by existing campaign-override logic.
    /// </summary>
    /// <param name="root">The authored game pack manifest.</param>
    /// <returns>The same XML element using the existing campaign root.</returns>
    internal static XElement AsCampaignRoot(XElement root)
    {
        if (root.Name != RootName)
            return root;
        if (
            ReadType(RootName, (string)root.Attribute(_typeAttribute))
            != ContentPackageType.GamePack
        )
            throw new InvalidDataException("The package manifest must declare Type=\"GamePack\".");
        root.Name = LegacyPackRoot;
        root.Attribute(_typeAttribute)?.Remove();
        return root;
    }
}
