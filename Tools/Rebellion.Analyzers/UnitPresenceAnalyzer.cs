using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Rebellion.Analyzers
{
    /// <summary>
    /// Requires unit consumers to distinguish actual occupants from pending assignments.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UnitPresenceAnalyzer : DiagnosticAnalyzer
    {
        public const string DiagnosticId = "REB0020";

        private static readonly DiagnosticDescriptor _rule = new(
            DiagnosticId,
            "Distinguish present units from assignments",
            "'{0}.GetChildren' includes incoming and unfinished units. Use {1} for present units or GetAssignedUnits<T>() for reservations and projections.",
            "Architecture",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(_rule);

        /// <summary>
        /// Checks both calls and captured method groups against the scene graph API.
        /// </summary>
        /// <param name="context">The analyzer initialization context.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
            {
                INamedTypeSymbol movable = start.Compilation.GetTypeByMetadataName(
                    "Rebellion.Game.Units.IMovable"
                );
                if (movable == null)
                    return;
                start.RegisterOperationAction(
                    operation => Analyze(operation, movable),
                    OperationKind.Invocation,
                    OperationKind.MethodReference
                );
            });
        }

        /// <summary>
        /// Identifies the actual container even through conditional access and explicit casts.
        /// </summary>
        /// <param name="context">The call or method reference.</param>
        /// <param name="movable">The unit interface in the current compilation.</param>
        private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol movable)
        {
            var (method, receiver) = context.Operation switch
            {
                IInvocationOperation call => (call.TargetMethod, call.Instance),
                IMethodReferenceOperation reference => (reference.Method, reference.Instance),
                _ => (null, null),
            };
            if (method?.Name != "GetChildren" || receiver == null)
                return;
            if (
                method.ContainingType.ToDisplayString()
                is not ("Rebellion.SceneGraph.BaseSceneNode" or "Rebellion.SceneGraph.ISceneNode")
            )
                return;

            string path = "/" + context.Operation.Syntax.SyntaxTree.FilePath.Replace('\\', '/');
            if (!IsConsumer(path))
                return;

            while (receiver is IConversionOperation cast)
                receiver = cast.Operand;
            ITypeSymbol child = method.TypeArguments.FirstOrDefault();
            bool mixed =
                child == null || child.ToDisplayString() == "Rebellion.SceneGraph.ISceneNode";
            if (!mixed && !IsUnit(child, movable))
                return;

            for (
                INamedTypeSymbol type = receiver.Type as INamedTypeSymbol;
                type != null;
                type = type.BaseType
            )
            {
                string query = type.ToDisplayString() switch
                {
                    "Rebellion.Game.Galaxy.Planet" => "GetStationedUnits<T>()",
                    "Rebellion.Game.Units.Fleet" =>
                        "GetOperationalCapitalShips() or the fleet's passenger queries",
                    "Rebellion.Game.Units.CapitalShip" => "GetEmbarkedUnits<T>()",
                    _ => null,
                };
                if (query == null)
                {
                    // A unit read through a base-typed parameter still needs a roster decision.
                    if (
                        mixed
                        || !SymbolEqualityComparer.Default.Equals(type, receiver.Type)
                        || type.ToDisplayString()
                            is not (
                                "Rebellion.SceneGraph.ContainerNode"
                                or "Rebellion.SceneGraph.ISceneNode"
                                or "Rebellion.SceneGraph.BaseSceneNode"
                            )
                    )
                        continue;
                    query = "the planet, fleet or ship's presence query";
                }
                // A planet can also contain non-unit records such as missions.
                if (
                    mixed
                    && type.Name == "Planet"
                    && path.IndexOf("/Game/Results/", StringComparison.OrdinalIgnoreCase) < 0
                    && !FiltersUnits(context.Operation, movable)
                )
                    return;

                context.ReportDiagnostic(
                    Diagnostic.Create(
                        _rule,
                        context.Operation.Syntax.GetLocation(),
                        type.Name,
                        query
                    )
                );
                return;
            }
        }

        /// <summary>
        /// Recognizes the shared interface as well as concrete units and constrained types.
        /// </summary>
        /// <param name="type">The requested child type.</param>
        /// <param name="movable">The shared unit interface.</param>
        /// <returns>Whether the read selects units.</returns>
        private static bool IsUnit(ITypeSymbol type, INamedTypeSymbol movable) =>
            SymbolEqualityComparer.Default.Equals(type, movable)
            || type.AllInterfaces.Contains(movable, SymbolEqualityComparer.Default);

        /// <summary>
        /// Checks whether a mixed traversal immediately selects a unit type using LINQ.
        /// </summary>
        /// <param name="operation">The child read.</param>
        /// <param name="movable">The shared unit interface.</param>
        /// <returns>Whether the consumer is selecting a unit roster.</returns>
        private static bool FiltersUnits(IOperation operation, INamedTypeSymbol movable)
        {
            IOperation parent = operation.Parent;
            while (parent is IConversionOperation or IArgumentOperation)
                parent = parent.Parent;
            return parent is IInvocationOperation call
                && call.TargetMethod.Name is "OfType" or "Cast"
                && call.TargetMethod.ContainingType.ToDisplayString() == "System.Linq.Enumerable"
                && IsUnit(call.TargetMethod.TypeArguments[0], movable);
        }

        /// <summary>
        /// Leaves storage, serialization and world generation free to traverse the entire graph.
        /// </summary>
        /// <param name="path">Normalized source file path.</param>
        /// <returns>True for systems that use rosters to make decisions or report results.</returns>
        private static bool IsConsumer(string path) =>
            path.IndexOf("/Assets/Scripts/Gameplay/", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("/Assets/Scripts/AI/", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("/Assets/Scripts/UI/", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("/Assets/Scripts/Game/Results/", StringComparison.OrdinalIgnoreCase)
                >= 0
            || path.IndexOf("/Assets/Scripts/Game/Messages/", StringComparison.OrdinalIgnoreCase)
                >= 0
            || path.IndexOf("/Assets/Scripts/Game/Missions/", StringComparison.OrdinalIgnoreCase)
                >= 0;
    }
}
