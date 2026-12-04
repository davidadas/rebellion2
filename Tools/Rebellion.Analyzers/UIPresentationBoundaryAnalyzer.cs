using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Rebellion.Analyzers
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UIPresentationBoundaryAnalyzer : DiagnosticAnalyzer
    {
        public const string DiagnosticId = "REB0017";

        private const string _uiDirectory = "/Assets/Scripts/UI/";

        private static readonly ImmutableArray<string> _presentationFileSuffixes =
            ImmutableArray.Create(
                "Evaluator.cs",
                "Projector.cs",
                "RenderData.cs",
                "RowBuilder.cs",
                "View.cs"
            );

        private static readonly DiagnosticDescriptor _rule = new(
            DiagnosticId,
            "Keep authoritative state out of UI presentation",
            "UI presentation may not access authoritative runtime member '{0}'. Use controller-supplied projected state.",
            "Architecture",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(_rule);

        /// <summary>
        /// Registers authoritative-state analysis for UI presentation code.
        /// </summary>
        /// <param name="context">The analyzer initialization context.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxNodeAction(AnalyzeIdentifier, SyntaxKind.IdentifierName);
            context.RegisterSyntaxNodeAction(
                AnalyzeMemberAccess,
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxKind.MemberBindingExpression
            );
        }

        /// <summary>
        /// Reports direct references to the authoritative game-root type from presentation code.
        /// </summary>
        /// <param name="context">The syntax-node analysis context.</param>
        private static void AnalyzeIdentifier(SyntaxNodeAnalysisContext context)
        {
            if (!IsPresentationFile(context.Node.SyntaxTree.FilePath))
                return;

            var identifier = (IdentifierNameSyntax)context.Node;
            if (
                context.SemanticModel.GetSymbolInfo(identifier, context.CancellationToken).Symbol
                    is not INamedTypeSymbol type
                || type.ToDisplayString() != "Rebellion.Game.GameRoot"
            )
                return;

            context.ReportDiagnostic(Diagnostic.Create(_rule, identifier.GetLocation(), type.Name));
        }

        /// <summary>
        /// Reports authoritative game-root and ownership-index access from presentation code.
        /// </summary>
        /// <param name="context">The syntax-node analysis context.</param>
        private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
        {
            if (!IsPresentationFile(context.Node.SyntaxTree.FilePath))
                return;

            ISymbol symbol = context
                .SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken)
                .Symbol;
            if (!IsAuthoritativeMember(symbol))
                return;

            context.ReportDiagnostic(
                Diagnostic.Create(_rule, context.Node.GetLocation(), symbol.Name)
            );
        }

        /// <summary>
        /// Returns whether a member exposes authoritative runtime state to presentation code.
        /// </summary>
        /// <param name="symbol">The referenced member.</param>
        /// <returns>True when the member crosses the presentation boundary.</returns>
        private static bool IsAuthoritativeMember(ISymbol symbol)
        {
            string containingType = symbol?.ContainingType?.ToDisplayString();
            return containingType == "Rebellion.Game.GameRoot"
                || (containingType == "UIContext" && symbol.Name == "Game")
                || (
                    containingType == "Rebellion.Game.Factions.Faction"
                    && symbol is IMethodSymbol
                    && symbol.Name.StartsWith("GetOwned", StringComparison.Ordinal)
                );
        }

        /// <summary>
        /// Returns whether a source path belongs to a UI presentation type.
        /// </summary>
        /// <param name="path">The syntax-tree file path.</param>
        /// <returns>True when the path is covered by the presentation boundary.</returns>
        private static bool IsPresentationFile(string path)
        {
            string normalized = "/" + (path ?? string.Empty).Replace('\\', '/');
            if (normalized.IndexOf(_uiDirectory, StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            foreach (string suffix in _presentationFileSuffixes)
            {
                if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
