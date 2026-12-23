using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Rebellion.Analyzers
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class GameplayPartialTypeAnalyzer : DiagnosticAnalyzer
    {
        public const string DiagnosticId = "REB0018";

        private static readonly DiagnosticDescriptor _rule = new(
            DiagnosticId,
            "Keep handwritten gameplay types together",
            "Gameplay type '{0}' is partial. Keep its definition together or extract a separate responsibility.",
            "Architecture",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(_rule);

        /// <summary>
        /// Registers type checks for handwritten gameplay code.
        /// </summary>
        /// <param name="context">The analyzer initialization context.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxNodeAction(
                AnalyzeType,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.InterfaceDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration
            );
        }

        /// <summary>
        /// Reports a partial declaration in the gameplay source directory.
        /// </summary>
        /// <param name="context">The type declaration being analyzed.</param>
        private static void AnalyzeType(SyntaxNodeAnalysisContext context)
        {
            var type = (TypeDeclarationSyntax)context.Node;
            if (!type.Modifiers.Any(SyntaxKind.PartialKeyword))
                return;

            string path = "/" + type.SyntaxTree.FilePath.Replace('\\', '/');
            if (path.IndexOf("/Assets/Scripts/Gameplay/", StringComparison.OrdinalIgnoreCase) < 0)
                return;

            context.ReportDiagnostic(
                Diagnostic.Create(_rule, type.Identifier.GetLocation(), type.Identifier.ValueText)
            );
        }
    }
}
