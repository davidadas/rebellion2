using System.Collections.Immutable;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;

namespace Rebellion.Analyzers.Tests
{
    [TestFixture]
    public sealed class GameplayPartialTypeAnalyzerTests
    {
        [TestCase("Assets/Scripts/Gameplay/Movement/Orders.cs", "partial class Orders {}", 1)]
        [TestCase(
            @"C:\repo\Assets\Scripts\Gameplay\Orders.cs",
            "partial record struct Orders {}",
            1
        )]
        [TestCase(
            "Assets/Scripts/Gameplay/Orders.cs",
            "partial class Orders {} partial class Orders {}",
            2
        )]
        [TestCase("Assets/Scripts/Gameplay/Orders.cs", "class Orders {}", 0)]
        [TestCase("Assets/Scripts/Gameplay/Orders.g.cs", "partial class Orders {}", 0)]
        [TestCase("Assets/Tests/Gameplay/Orders.cs", "partial class Orders {}", 0)]
        [TestCase("Assets/Scripts/GameplayTools/Orders.cs", "partial class Orders {}", 0)]
        public async Task AnalyzeType_SourceDeclaration_ReportsOnlyHandwrittenGameplayPartialsAsync(
            string path,
            string source,
            int expected
        )
        {
            CSharpCompilation compilation = CSharpCompilation.Create(
                "AnalyzerTests",
                new[] { CSharpSyntaxTree.ParseText(source, path: path) },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            ImmutableArray<Diagnostic> diagnostics = await compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new GameplayPartialTypeAnalyzer())
                )
                .GetAnalyzerDiagnosticsAsync();
            Assert.AreEqual(expected, diagnostics.Length);
            foreach (Diagnostic diagnostic in diagnostics)
                Assert.AreEqual(GameplayPartialTypeAnalyzer.DiagnosticId, diagnostic.Id);
        }
    }
}
