using System.Text;
using System.Xml;
using System.Xml.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Read the opt-in surface without loading Unity assemblies or reflecting over live results.
const string game = "Assets/Scripts/Game";
const string gameplay = "Assets/Scripts/Gameplay/Scripting";
bool check = args.Contains("--check");
string? schema = args.SingleOrDefault(a => a != "--check");
var contracts = new SortedDictionary<string, Contract>(StringComparer.Ordinal);
var names = new HashSet<string>(StringComparer.Ordinal);
var sources = Directory
    .EnumerateFiles(game, "*.cs", SearchOption.AllDirectories)
    .Order(StringComparer.Ordinal)
    .Append($"{gameplay}/GameTriggerMatcher.cs");
foreach (var file in sources)
{
    var text = File.ReadAllText(file);
    if (
        !text.Contains("ScriptResult")
        && !text.Contains("ScriptField")
        && !text.Contains("Qualifies")
    )
        continue;
    var root = CSharpSyntaxTree.ParseText(text, path: file).GetRoot();
    foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
    {
        var id = type.Identifier.ValueText;
        if (Attributes(type, "ScriptResult").SingleOrDefault() is { } attr)
        {
            var name = Name(attr, 0);
            if (!names.Add(name))
                throw new InvalidDataException($"Duplicate event {name}");
            var predicate = attr.ArgumentList!.Arguments.Skip(1).SingleOrDefault();
            if (
                predicate != null
                && (
                    predicate.NameEquals?.Name.Identifier.ValueText != "Predicate"
                    || predicate.Expression.Kind()
                        is not (
                            SyntaxKind.TrueLiteralExpression
                            or SyntaxKind.FalseLiteralExpression
                        )
                )
            )
                throw new InvalidDataException($"Expected a literal Predicate flag on {name}");
            var contract = new Contract(
                name,
                id,
                predicate?.Expression.IsKind(SyntaxKind.TrueLiteralExpression) == true
            );
            contracts.Add(id, contract);
            foreach (var filter in Attributes(type, "ScriptFilter"))
            {
                if (!contract.Predicate || Arg(filter, 1) is not TypeOfExpressionSyntax value)
                    throw new InvalidDataException($"Expected a predicate and typeof on {filter}");
                contract.Filters.Add(Name(filter, 0), new(value.Type.ToString(), null));
            }
        }

        foreach (var member in type.Members)
        {
            if (
                id == "GameTriggerMatcher"
                && member is MethodDeclarationSyntax methodDeclaration
                && methodDeclaration.Identifier.ValueText == "Qualifies"
            )
            {
                // Only supply the inputs this rule consumes. Resolve the result by its declared type.
                var parameters = methodDeclaration
                    .ParameterList.Parameters.Select(p => p.Type!.ToString())
                    .ToArray();
                var ownerType = parameters.Single(contracts.ContainsKey);
                var target = contracts[ownerType];
                if (!target.Predicate || target.PredicateArguments != null)
                    throw new InvalidDataException(
                        $"Unexpected or duplicate predicate for {ownerType}"
                    );
                target.PredicateArguments = string.Join(
                    ", ",
                    parameters.Select(parameter =>
                        parameter == ownerType ? "r"
                        : parameter == target.Name + "Trigger" ? "f"
                        : parameter == "GameRoot" ? "game"
                        : throw new InvalidDataException(
                            $"Unsupported predicate input {parameter} for {ownerType}"
                        )
                    )
                );
            }
            foreach (var field in Attributes(member, "ScriptField"))
            {
                var (owner, fieldType, access) = member switch
                {
                    PropertyDeclarationSyntax property => (
                        id,
                        property.Type.ToString(),
                        $"r.{property.Identifier}"
                    ),
                    MethodDeclarationSyntax method when id == "GameTriggerMatcher" => (
                        method.ParameterList.Parameters.Single().Type!.ToString(),
                        method.ReturnType.ToString(),
                        $"GameTriggerMatcher.{method.Identifier}(r)"
                    ),
                    _ => throw new InvalidDataException($"Unsupported declaration for {field}"),
                };
                if (!contracts.TryGetValue(owner, out var current))
                    throw new InvalidDataException($"Unregistered result {owner} on {field}");
                if (
                    type
                        .Members.OfType<EnumDeclarationSyntax>()
                        .Any(e => e.Identifier.ValueText == fieldType)
                )
                    fieldType = $"{id}.{fieldType}";
                bool bind = !Arg(field, 0).IsKind(SyntaxKind.NullLiteralExpression);
                if (bind)
                    current.Bindings.Add(Name(field, 0), new(fieldType, access));
                if (field.ArgumentList!.Arguments.Count == 2)
                {
                    string filter = Name(field, 1);
                    bool node =
                        filter.EndsWith("InstanceID", StringComparison.Ordinal)
                        && fieldType != "string";
                    current.Filters.Add(
                        filter,
                        node ? new("string", access + "?.InstanceID") : new(fieldType, access)
                    );
                }
                else if (!bind)
                    throw new InvalidDataException($"Empty script field on {owner}");
            }
        }
    }
}
if (contracts.Count == 0)
    throw new InvalidDataException("No result contracts found.");
var all = contracts.Values.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
var definitions = new StringBuilder(
    """
using System;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;
namespace Rebellion.Game.Scripting {
"""
);
var matches = new StringBuilder();
var bindings = new StringBuilder();
var byName = new StringBuilder();
var types = new StringBuilder();
var choices = new StringBuilder();
foreach (var c in all)
{
    foreach (string reserved in new[] { "SourceEventInstanceID", "Bindings", "ResultType" })
        if (c.Filters.ContainsKey(reserved))
            throw new InvalidDataException($"Reserved filter {reserved} on {c.Name}");
    definitions.AppendLine(
        $"[PersistableObject(Name = \"{c.Name}\")] public sealed class {c.Name}Trigger : GameTrigger {{"
    );
    definitions.AppendLine(
        $"[PersistableIgnore] internal override Type ResultType => typeof({c.Result});"
    );
    matches.Append($"{c.Name}Trigger f => result is {c.Result} r");
    byName.AppendLine($"\"{c.Name}\" => typeof({c.Result}),");
    choices.AppendLine($"      <xs:element name=\"{c.Name}\" type=\"{c.Name}TriggerType\"/>");
    types.AppendLine($"  <xs:complexType name=\"{c.Name}TriggerType\">");
    types.AppendLine("    <xs:sequence>");
    foreach (var (name, field) in c.Filters)
    {
        if (field.Type == "MissionParticipantFilter")
        {
            types.AppendLine(
                $"      <xs:element name=\"{name}\" type=\"MissionParticipantSelectorsType\" minOccurs=\"0\"/>"
            );
            definitions.AppendLine($"public {field.Type} {name} {{ get; set; }}");
        }
    }
    types.AppendLine(
        "      <xs:element name=\"Bindings\" type=\"TriggerArgumentBindingsType\" minOccurs=\"0\"/>"
    );
    types.AppendLine("    </xs:sequence>");
    foreach (
        var (name, field) in c.Filters.Where(pair => pair.Value.Type != "MissionParticipantFilter")
    )
    {
        var xsd = field.Type switch
        {
            "string" => "NonBlankStringType",
            "bool" => "xs:boolean",
            "int" => "xs:int",
            "SpaceCombatResult.BattleOutcome" => "CombatSideType",
            _ => field.Type + "Type",
        };
        types.AppendLine($"    <xs:attribute name=\"{name}\" type=\"{xsd}\" use=\"optional\"/>");
        string optional = field.Type == "string" ? "" : "?";
        definitions.AppendLine(
            $"[PersistableAttribute] public {field.Type}{optional} {name} {{ get; set; }}"
        );
        if (field.Access != null)
            matches.Append(
                field.Type == "string"
                    ? $" && MatchesInstanceID(f.{name}, {field.Access})"
                    : $" && (!f.{name}.HasValue || f.{name}.Value == {field.Access})"
            );
    }
    if (c.Predicate)
    {
        if (c.PredicateArguments == null)
            throw new InvalidDataException($"Missing predicate for {c.Name}");
        matches.Append($" && Qualifies({c.PredicateArguments})");
    }
    matches.AppendLine(",");
    types.AppendLine(
        "    <xs:attribute name=\"SourceEventInstanceID\" type=\"NonBlankStringType\" use=\"optional\"/>"
    );
    types.AppendLine("  </xs:complexType>");
    definitions.AppendLine("}");
    foreach (var (name, field) in c.Bindings)
        bindings.AppendLine(
            $"Add<{c.Result}, {field.Type}>(arguments, \"{name}\", r => {field.Access});"
        );
}
definitions.AppendLine("}");
var runtime = $$"""
using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    public static partial class GameTriggerMatcher
    {
        internal static bool Matches(GameTrigger definition, GameResult result, GameRoot game = null) =>
            MatchesInstanceID(definition.SourceEventInstanceID, result?.SourceEventInstanceID)
            && (definition switch
            {
                {{matches}}
                _ => throw new InvalidOperationException($"Unsupported trigger '{definition.GetType().Name}'.")
            });

        public static IReadOnlyDictionary<string, Type> GetArgumentsByName(string name) =>
            GameTriggerArguments.ForResult(name switch
            {
                {{byName}}
                _ => null
            });
    }

    internal static partial class GameTriggerArguments
    {
        private static IReadOnlyDictionary<(Type, string), GameTriggerArgument> Build()
        {
            Dictionary<(Type, string), GameTriggerArgument> arguments = new();
            {{bindings}}
            return arguments;
        }
    }
}
""";
var arguments = new StringBuilder();
foreach (var name in all.SelectMany(c => c.Bindings.Keys).Distinct().Order(StringComparer.Ordinal))
    arguments.AppendLine($"      <xs:enumeration value=\"{name}\"/>");

// Validate both generated syntax trees before writing any part of the contract.
var subscriptions = Code(definitions.ToString());
var matcher = Code(runtime);
if (schema != null)
{
    var xml = ReplaceSection(
        File.ReadAllText(schema),
        "arguments",
        $$"""
  <xs:simpleType name="TriggerArgumentType">
    <xs:restriction base="xs:string">
{{arguments}}    </xs:restriction>
  </xs:simpleType>
"""
    );
    xml = ReplaceSection(
        xml,
        "subscriptions",
        $$"""
{{types}}  <xs:complexType name="TriggersType">
    <xs:choice minOccurs="1" maxOccurs="unbounded">
{{choices}}    </xs:choice>
  </xs:complexType>
"""
    );
    using var reader = XmlReader.Create(new StringReader(xml));
    var set = new XmlSchemaSet();
    set.Add(null, reader);
    set.Compile();
    Output(schema, xml);
}
Output($"{game}/Scripting/ResultContracts.g.cs", subscriptions);
Output($"{gameplay}/ResultMatchers.g.cs", matcher);
Console.WriteLine(
    $"{all.Count} result contracts, {all.Sum(c => c.Bindings.Count)} typed arguments."
);

static IEnumerable<AttributeSyntax> Attributes(MemberDeclarationSyntax member, string name) =>
    member
        .AttributeLists.SelectMany(list => list.Attributes)
        .Where(a =>
        {
            var identifier = a.Name.GetLastToken().ValueText;
            if (identifier != name && identifier != name + "Attribute")
                return false;
            if (a.ArgumentList?.Arguments.Any(argument => argument.NameColon != null) != false)
                throw new InvalidDataException($"Expected positional constructor arguments in {a}");
            return true;
        });

static ExpressionSyntax Arg(AttributeSyntax attr, int index) =>
    attr.ArgumentList!.Arguments[index].Expression;
static string Name(AttributeSyntax attr, int index)
{
    if (
        Arg(attr, index) is LiteralExpressionSyntax literal
        && literal.Token.Value is string name
        && SyntaxFacts.IsValidIdentifier(name)
    )
        return XmlConvert.VerifyNCName(name);
    throw new InvalidDataException($"Expected a stable identifier in {attr}");
}

static string ReplaceSection(string text, string section, string replacement)
{
    string start = $"  <!-- ResultContracts: {section} -->";
    string end = $"  <!-- ResultContracts: end {section} -->";
    int i = text.IndexOf(start, StringComparison.Ordinal);
    int j = text.IndexOf(end, StringComparison.Ordinal);
    if (
        i < 0
        || j <= i
        || i != text.LastIndexOf(start, StringComparison.Ordinal)
        || j != text.LastIndexOf(end, StringComparison.Ordinal)
    )
        throw new InvalidDataException($"Missing or duplicate schema markers for {section}.");
    return text[..(i + start.Length)] + "\n" + replacement + "\n" + text[j..];
}

static string Code(string source)
{
    var tree = CSharpSyntaxTree.ParseText(source);
    if (tree.GetDiagnostics().Any())
        throw new InvalidDataException(string.Join("\n", tree.GetDiagnostics()));
    return "// <auto-generated/>\n// Generated by Tools/ResultContracts. Edit the annotated results instead.\n"
        + tree.GetRoot().NormalizeWhitespace(eol: "\n").ToFullString()
        + "\n";
}

void Output(string file, string text)
{
    text = text.ReplaceLineEndings("\n");
    if (File.Exists(file) && File.ReadAllText(file).ReplaceLineEndings("\n") == text)
        return;
    if (check)
        throw new InvalidDataException(
            $"Stale {file}. Run dotnet run --project Tools/ResultContracts"
        );
    File.WriteAllText(file, text);
}

record Field(string Type, string? Access);

record Contract(string Name, string Result, bool Predicate)
{
    public string? PredicateArguments { get; set; }
    public SortedDictionary<string, Field> Bindings { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, Field> Filters { get; } = new(StringComparer.Ordinal);
}
