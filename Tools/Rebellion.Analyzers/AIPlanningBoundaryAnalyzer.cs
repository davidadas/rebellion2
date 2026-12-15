using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Rebellion.Analyzers
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class AIPlanningBoundaryAnalyzer : DiagnosticAnalyzer
    {
        public const string DiagnosticId = "REB0016";

        private const string _planningDirectory = "/Assets/Scripts/AI/Strategic/";

        private static readonly ImmutableHashSet<string> _planningAreas = ImmutableHashSet.Create(
            StringComparer.OrdinalIgnoreCase,
            "Demands",
            "Planners",
            "Scorers",
            "Selectors"
        );

        private static readonly DiagnosticDescriptor _rule = new(
            DiagnosticId,
            "Keep authoritative entity discovery out of AI planning",
            "AI planning may not call authoritative entity query '{0}'. Use AIAssessment or the faction view.",
            "Architecture",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(_rule);

        /// <summary>
        /// Registers authoritative-query analysis for strategic AI planning code.
        /// </summary>
        /// <param name="context">The analyzer initialization context.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
            context.RegisterSyntaxNodeAction(
                AnalyzeMemberAccess,
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxKind.MemberBindingExpression
            );
        }

        /// <summary>
        /// Reports authoritative scene and ownership queries from AI planning code.
        /// </summary>
        /// <param name="context">The syntax-node analysis context.</param>
        private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
        {
            if (!IsPlanningFile(context.Node.SyntaxTree.FilePath))
                return;

            var invocation = (InvocationExpressionSyntax)context.Node;
            if (
                context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol
                    is not IMethodSymbol method
                || !IsAuthoritativeEntityQuery(method)
            )
                return;

            context.ReportDiagnostic(
                Diagnostic.Create(_rule, invocation.Expression.GetLocation(), method.Name)
            );
        }

        /// <summary>
        /// Reports direct access to the authoritative scene-node index from AI planning code.
        /// </summary>
        /// <param name="context">The syntax-node analysis context.</param>
        private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
        {
            if (!IsPlanningFile(context.Node.SyntaxTree.FilePath))
                return;

            ISymbol symbol = context
                .SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken)
                .Symbol;
            if (
                symbol?.Name != "NodesByInstanceID"
                || symbol.ContainingType?.ToDisplayString() != "Rebellion.Game.GameRoot"
            )
                return;

            context.ReportDiagnostic(
                Diagnostic.Create(_rule, context.Node.GetLocation(), symbol.Name)
            );
        }

        /// <summary>
        /// Returns whether a source path belongs to a strategic AI planning area.
        /// </summary>
        /// <param name="path">The syntax-tree file path.</param>
        /// <returns>True when the path is covered by the planning boundary.</returns>
        private static bool IsPlanningFile(string path)
        {
            string normalized = "/" + (path ?? string.Empty).Replace('\\', '/');
            int rootIndex = normalized.LastIndexOf(
                _planningDirectory,
                StringComparison.OrdinalIgnoreCase
            );
            if (rootIndex < 0)
                return false;

            string relative = normalized.Substring(rootIndex + _planningDirectory.Length);
            if (relative.Equals("AIStrategicPlan.cs", StringComparison.OrdinalIgnoreCase))
                return true;

            int separator = relative.IndexOf('/');
            return separator > 0 && _planningAreas.Contains(relative.Substring(0, separator));
        }

        /// <summary>
        /// Returns whether a method directly discovers entities from authoritative runtime state.
        /// </summary>
        /// <param name="method">The invoked method.</param>
        /// <returns>True when planning must use a turn-scoped projection instead.</returns>
        private static bool IsAuthoritativeEntityQuery(IMethodSymbol method)
        {
            string containingType = method.ContainingType?.ToDisplayString();
            return (
                    containingType == "Rebellion.Game.GameRoot"
                    && (
                        method.Name.StartsWith("GetSceneNode", StringComparison.Ordinal)
                        || method.Name == "GetRegisteredSceneNodesByType"
                    )
                )
                || (
                    containingType == "Rebellion.Game.Factions.Faction"
                    && method.Name.StartsWith("GetOwned", StringComparison.Ordinal)
                );
        }
    }
}
