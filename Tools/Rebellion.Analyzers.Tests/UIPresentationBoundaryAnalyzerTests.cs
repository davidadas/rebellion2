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
    public sealed class UIPresentationBoundaryAnalyzerTests
    {
        private const string _supportSource = """
            public sealed class UIContext
            {
                public Rebellion.Game.GameRoot Game => null;
            }

            namespace Rebellion.Game
            {
                public sealed class GameRoot
                {
                    public int CurrentTick => 0;
                    public object Config => null;
                    public T GetSceneNodeByInstanceID<T>(string id) where T : class => null;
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

        [TestCase("PlanetProjector.cs")]
        [TestCase("PlanetView.cs")]
        [TestCase("PlanetRenderData.cs")]
        [TestCase("PlanetRowBuilder.cs")]
        [TestCase("PlanetFilterEvaluator.cs")]
        public async Task GameRootType_InPresentationFile_ReportsDiagnosticAsync(string file)
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { int Read(Rebellion.Game.GameRoot game) => game.CurrentTick; }",
                "Assets/Scripts/UI/Feature/" + file
            );

            Assert.IsNotEmpty(diagnostics);
            Assert.IsTrue(
                diagnostics.All(diagnostic =>
                    diagnostic.Id == UIPresentationBoundaryAnalyzer.DiagnosticId
                )
            );
        }

        [Test]
        public async Task UIContextGame_InProjector_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(UIContext context) => context.Game; }",
                "Assets/Scripts/UI/Feature/SubjectProjector.cs"
            );

            Assert.AreEqual(UIPresentationBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task UIContextGame_WithNullConditional_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(UIContext context) => context?.Game; }",
                "Assets/Scripts/UI/Feature/SubjectProjector.cs"
            );

            Assert.AreEqual(UIPresentationBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [Test]
        public async Task OwnershipQuery_InRowBuilder_ReportsDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.Factions.Faction faction) => faction.GetOwnedUnitsByType<object>(); }",
                "Assets/Scripts/UI/Feature/SubjectRowBuilder.cs"
            );

            Assert.AreEqual(UIPresentationBoundaryAnalyzer.DiagnosticId, diagnostics.Single().Id);
        }

        [TestCase("Assets/Scripts/UI/Feature/SubjectController.cs")]
        [TestCase("Assets/Scripts/Gameplay/SubjectProjector.cs")]
        public async Task GameRoot_OutsidePresentationBoundary_DoesNotReportDiagnosticAsync(
            string path
        )
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { int Read(Rebellion.Game.GameRoot game) => game.CurrentTick; }",
                path
            );

            Assert.IsEmpty(diagnostics);
        }

        [Test]
        public async Task DetachedPresentationData_InProjector_DoesNotReportDiagnosticAsync()
        {
            ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(
                "class Subject { object Read(Rebellion.Game.Factions.Faction faction) => faction; }",
                "Assets/Scripts/UI/Feature/SubjectProjector.cs"
            );

            Assert.IsEmpty(diagnostics);
        }

        /// <summary>
        /// Runs the presentation-boundary analyzer against one source file.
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
                ImmutableArray.Create<DiagnosticAnalyzer>(new UIPresentationBoundaryAnalyzer());

            return await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        }
    }
}
