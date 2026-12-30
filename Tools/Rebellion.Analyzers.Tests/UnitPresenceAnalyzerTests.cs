using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;

namespace Rebellion.Analyzers.Tests
{
    [TestFixture]
    public sealed class UnitPresenceAnalyzerTests
    {
        private const string _model = """
            namespace Rebellion.SceneGraph
            {
                public interface ISceneNode
                {
                    T[] GetChildren<T>(bool recursive = false);
                }
                public class BaseSceneNode : ISceneNode
                {
                    public T[] GetChildren<T>(bool recursive = false) => null;
                    public ISceneNode[] GetChildren() => null;
                }
            }
            namespace Rebellion.Game.Units
            {
                using Rebellion.SceneGraph;
                public interface IMovable : ISceneNode { }
                public class Officer : BaseSceneNode, IMovable { }
                public class CapitalShip : BaseSceneNode, IMovable
                {
                    public T[] GetEmbarkedUnits<T>() => null;
                }
                public class Fleet : BaseSceneNode, IMovable
                {
                    public Officer[] GetOfficers() => null;
                    public Officer[] GetAssignedOfficers() => null;
                }
            }
            namespace Rebellion.Game.Galaxy
            {
                public class Planet : Rebellion.SceneGraph.BaseSceneNode
                {
                    public T[] GetStationedUnits<T>() => null;
                }
            }
            """;

        [TestCase("Gameplay", "fleet.GetChildren<CapitalShip>();", "GetOperationalCapitalShips")]
        [TestCase("AI", "var alias = ship; alias?.GetChildren<Officer>();", "GetEmbarkedUnits")]
        [TestCase("UI", "planet?.GetChildren<IMovable>();", "GetStationedUnits")]
        [TestCase(
            "Game/Results",
            "fleet.GetChildren<ISceneNode>(recursive: true);",
            "GetOperationalCapitalShips"
        )]
        [TestCase(
            "Game/Missions",
            "((ISceneNode)fleet).GetChildren<Officer>();",
            "GetOperationalCapitalShips"
        )]
        [TestCase(
            "Game/Messages",
            "Func<bool,Officer[]> read = ship.GetChildren<Officer>;",
            "GetEmbarkedUnits"
        )]
        [TestCase(
            "Gameplay",
            "ISceneNode target = fleet; target.GetChildren<Officer>();",
            "presence query"
        )]
        [TestCase("UI", "planet.GetChildren().OfType<Officer>();", "GetStationedUnits")]
        [TestCase("AI", "planet.GetChildren().OfType<IMovable>();", "GetStationedUnits")]
        [TestCase(
            "AI",
            "planet.GetChildren().Where(n => n is Officer or Fleet);",
            "GetStationedUnits"
        )]
        [TestCase(
            "Gameplay",
            "var nodes = planet.GetChildren(); foreach (var node in nodes) if (node is Officer) return;",
            "GetStationedUnits"
        )]
        [TestCase(
            "UI",
            "foreach (var node in planet.GetChildren()) if (node is Officer or CapitalShip) return;",
            "GetStationedUnits"
        )]
        [TestCase(
            "AI",
            "var nodes = planet.GetChildren(); if (ship != null) nodes = new ISceneNode[0]; nodes.OfType<Officer>();",
            "GetStationedUnits"
        )]
        [TestCase(
            "AI",
            "ISceneNode target = fleet; target.GetChildren<ISceneNode>(true).OfType<Officer>();",
            "presence query"
        )]
        [TestCase(
            "Gameplay",
            "planet.GetChildren().Where(node => node is Officer);",
            "GetStationedUnits"
        )]
        [TestCase(
            "UI",
            "var children = planet.GetChildren(); children.OfType<Officer>();",
            "GetStationedUnits"
        )]
        [TestCase(
            "Gameplay",
            "var nodes = planet.GetChildren(); var copy = nodes; copy.Any(n => n is Officer o);",
            "GetStationedUnits"
        )]
        [TestCase(
            "AI",
            "ISceneNode[] nodes; nodes = planet.GetChildren(); nodes.ToArray().Cast<Officer>();",
            "GetStationedUnits"
        )]
        [TestCase(
            "UI",
            "planet.GetChildren().Where(n => n != null).OfType<Officer>();",
            "GetStationedUnits"
        )]
        [TestCase(
            "UI",
            "var nodes = planet.GetChildren(); nodes = nodes.ToArray(); nodes.OfType<Officer>();",
            "GetStationedUnits"
        )]
        [TestCase("AI", "planet.GetChildren().Count(n => n is Officer { });", "GetStationedUnits")]
        [TestCase(
            "UI",
            "var nodes = planet?.GetChildren(); nodes?.OfType<Officer>();",
            "GetStationedUnits"
        )]
        [TestCase("Gameplay", "ship.GetChildren();", "GetEmbarkedUnits")]
        public async Task Analyze_UnitTraversal_ExplainsWhichQueryToUseAsync(
            string area,
            string statement,
            string expected
        )
        {
            Diagnostic diagnostic = (await AnalyzeAsync(area, statement)).Single();
            Assert.AreEqual(UnitPresenceAnalyzer.DiagnosticId, diagnostic.Id);
            Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
            StringAssert.Contains(expected, diagnostic.GetMessage());
            StringAssert.Contains("GetAssignedUnits", diagnostic.GetMessage());
        }

        [TestCase("AI", "fleet.GetOfficers(); fleet.GetAssignedOfficers();")]
        [TestCase("UI", "ship.GetEmbarkedUnits<Officer>(); planet.GetStationedUnits<Fleet>();")]
        [TestCase("Gameplay", "planet.GetChildren<Planet>(); new Other().GetChildren<Officer>();")]
        [TestCase("Gameplay", "var nodes = planet.GetChildren(); nodes.OfType<Planet>();")]
        [TestCase(
            "Gameplay",
            "ISceneNode other = ship; foreach (var node in planet.GetChildren()) if (other is Officer) return;"
        )]
        [TestCase(
            "UI",
            "ISceneNode other = ship; planet.GetChildren().Where(n => other is Officer);"
        )]
        [TestCase(
            "AI",
            "var nodes = planet.GetChildren(); nodes = new ISceneNode[0]; nodes.OfType<Officer>();"
        )]
        [TestCase("Gameplay", "planet.GetChildren().Select(n => new Officer()).OfType<Officer>();")]
        [TestCase("Generation", "fleet.GetChildren<Officer>();")]
        [TestCase("Game/Units", "ship.GetChildren<Officer>();")]
        public async Task Analyze_ExplicitQueriesOrUnrelatedTraversal_AllowsReadAsync(
            string area,
            string statement
        )
        {
            Assert.IsEmpty(await AnalyzeAsync(area, statement));
        }

        /// <summary>
        /// Compiles a caller separately from the scene model and checks its bound reads.
        /// </summary>
        /// <param name="area">The caller's script directory.</param>
        /// <param name="statement">The roster query to compile.</param>
        /// <returns>Diagnostics emitted by the presence rule.</returns>
        private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(
            string area,
            string statement
        )
        {
            string code = $$"""
                using System;
                using System.Linq;
                using Rebellion.Game.Galaxy;
                using Rebellion.Game.Units;
                using Rebellion.SceneGraph;
                class Other { public T[] GetChildren<T>() => null; }
                class Consumer
                {
                    void Run(Planet planet, Fleet fleet, CapitalShip ship)
                    {
                        {{statement}}
                    }
                }
                """;
            CSharpCompilation compilation = CSharpCompilation.Create(
                "UnitPresenceTests",
                new[]
                {
                    CSharpSyntaxTree.ParseText(_model),
                    CSharpSyntaxTree.ParseText(code, path: $@"Assets\Scripts\{area}\Consumer.cs"),
                },
                new[]
                {
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                    MetadataReference.CreateFromFile(
                        System.Reflection.Assembly.Load("System.Runtime").Location
                    ),
                },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            Assert.IsEmpty(
                compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            );
            return await compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new UnitPresenceAnalyzer())
                )
                .GetAnalyzerDiagnosticsAsync();
        }
    }
}
