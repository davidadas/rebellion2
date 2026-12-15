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
    public sealed class AIPlanningBoundaryAnalyzerTests
    {
        private const string _supportSource = """
            namespace Rebellion.Game
            {
                public sealed class GameRoot
                {
                    public int CurrentTick => 0;
                    public object Config => null;
                    public System.Collections.Generic.Dictionary<string, object> NodesByInstanceID = new();
                    public T GetSceneNodeByInstanceID<T>(string id) where T : class => null;
                    public System.Collections.Generic.List<T> GetSceneNodesByType<T>() where T : class => new();
                    public System.Collections.Generic.List<T> GetRegisteredSceneNodesByType<T>() where T : class => new();
                }
            }

            namespace Rebellion.Game.Factions
            {
                public sealed class Faction
                {
                    public System.Collections.Generic.List<T> GetOwnedUnitsByType<T>() => new();
                }
            }
            """;

        [TestCase("Planners/Planner.cs")]
        [TestCase("Scorers/Scorer.cs")]
        [TestCase("Demands/Demand.cs")]
        [TestCase("Selectors/Selector.cs")]
        [TestCase("AIStrategicPlan.cs")]
        public async Task AuthoritativeSceneQuery_InPlanningArea_ReportsDiagnosticAsync(string file)
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.GameRoot game) => game.GetSceneNodeByInstanceID<object>(\"id\"); }",
                "Assets/Scripts/AI/Strategic/" + file
            );

            Assert.AreEqual(AIPlanningBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task AuthoritativeOwnershipQuery_InPlanner_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.Factions.Faction faction) => faction.GetOwnedUnitsByType<object>(); }",
                "Assets/Scripts/AI/Strategic/Planners/Planner.cs"
            );

            Assert.AreEqual(AIPlanningBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task AuthoritativeSceneEnumeration_InPlanner_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.GameRoot game) => game.GetSceneNodesByType<object>(); }",
                "Assets/Scripts/AI/Strategic/Planners/Planner.cs"
            );

            Assert.AreEqual(AIPlanningBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task RegisteredSceneEnumeration_InPlanner_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.GameRoot game) => game.GetRegisteredSceneNodesByType<object>(); }",
                "Assets/Scripts/AI/Strategic/Planners/Planner.cs"
            );

            Assert.AreEqual(AIPlanningBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task AuthoritativeNodeIndex_InPlanner_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.GameRoot game) => game.NodesByInstanceID[\"id\"]; }",
                "Assets/Scripts/AI/Strategic/Planners/Planner.cs"
            );

            Assert.AreEqual(AIPlanningBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task AuthoritativeNodeIndex_WithNullConditional_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.GameRoot game) => game?.NodesByInstanceID; }",
                "Assets/Scripts/AI/Strategic/Planners/Planner.cs"
            );

            Assert.AreEqual(AIPlanningBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [TestCase("Assets/Scripts/AI/Strategic/AIAssessment.cs")]
        [TestCase("Assets/Scripts/AI/Strategic/Proposals/Proposal.cs")]
        [TestCase("Assets/Scripts/Gameplay/Command.cs")]
        public async Task AuthoritativeQuery_OutsidePlanningArea_DoesNotReportDiagnosticAsync(
            string path
        )
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.GameRoot game) => game.GetSceneNodeByInstanceID<object>(\"id\"); }",
                path
            );

            Assert.IsEmpty(diagnostics);
        }

        [Test]
        public async Task GameConfiguration_InPlanner_DoesNotReportDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { int Read(Rebellion.Game.GameRoot game) => game.CurrentTick; }",
                "Assets/Scripts/AI/Strategic/Planners/Planner.cs"
            );

            Assert.IsEmpty(diagnostics);
        }

        /// <summary>
        /// Runs the planning-boundary analyzer against one source file.
        /// </summary>
        /// <param name="source">The C# source to analyze.</param>
        /// <param name="path">The syntax-tree path used to scope the rule.</param>
        /// <returns>The analyzer diagnostics.</returns>
        private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(
            string source,
            string path
        )
        {
            CSharpCompilation compilation = CSharpCompilation.Create(
                "AnalyzerTests",
                new[]
                {
                    CSharpSyntaxTree.ParseText(source, path: path),
                    CSharpSyntaxTree.ParseText(
                        _supportSource,
                        path: "Assets/Scripts/Game/GameRoot.cs"
                    ),
                },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            Assert.IsEmpty(
                compilation
                    .GetDiagnostics()
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            );
            ImmutableArray<DiagnosticAnalyzer> analyzers =
                ImmutableArray.Create<DiagnosticAnalyzer>(new AIPlanningBoundaryAnalyzer());

            return await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        }
    }
}
