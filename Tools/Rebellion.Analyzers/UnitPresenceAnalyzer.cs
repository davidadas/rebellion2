using System;
using System.Collections.Generic;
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
            (IMethodSymbol method, IOperation receiver) = context.Operation switch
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
                        !SymbolEqualityComparer.Default.Equals(type, receiver.Type)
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
                // Planets and generic scene nodes can also contain non-unit records.
                if (
                    mixed
                    && type.Name is not ("Fleet" or "CapitalShip")
                    && !(
                        type.Name == "Planet"
                        && path.IndexOf("/Game/Results/", StringComparison.OrdinalIgnoreCase) >= 0
                    )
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
        /// Follows a mixed traversal through LINQ and local aliases in the containing member.
        /// </summary>
        /// <param name="operation">The child read.</param>
        /// <param name="movable">The shared unit interface.</param>
        /// <returns>Whether the consumer is selecting a unit roster.</returns>
        private static bool FiltersUnits(IOperation operation, INamedTypeSymbol movable)
        {
            if (SelectsUnits(operation, movable, out ILocalSymbol local))
                return true;
            if (local == null)
                return false;

            IOperation scope = operation;
            IBlockOperation block = null;
            while (scope.Parent != null)
            {
                scope = scope.Parent;
                block ??= scope as IBlockOperation;
            }
            HashSet<ILocalSymbol> aliases = new(SymbolEqualityComparer.Default) { local };
            foreach (
                ILocalReferenceOperation read in scope
                    .Descendants()
                    .OfType<ILocalReferenceOperation>()
            )
            {
                if (
                    read.Syntax.SpanStart < operation.Syntax.Span.End
                    || !aliases.Contains(read.Local)
                )
                    continue;
                if (
                    read.Parent is ISimpleAssignmentOperation assignment
                    && assignment.Target == read
                )
                {
                    // A conditional replacement can leave the original roster in use.
                    if (
                        assignment.Parent is IExpressionStatementOperation statement
                        && statement.Parent == block
                        && !assignment
                            .Value.DescendantsAndSelf()
                            .OfType<ILocalReferenceOperation>()
                            .Any(source => aliases.Contains(source.Local))
                    )
                        aliases.Remove(read.Local);
                    continue;
                }
                if (SelectsUnits(read, movable, out ILocalSymbol alias))
                    return true;
                if (alias != null)
                    aliases.Add(alias);
            }
            return false;
        }

        /// <summary>
        /// Gets the local receiving a sequence in a declaration or assignment.
        /// </summary>
        /// <param name="value">The expression supplying the sequence.</param>
        /// <returns>The receiving local, if any.</returns>
        private static ILocalSymbol StoredLocal(IOperation value) =>
            value.Parent switch
            {
                IVariableInitializerOperation { Parent: IVariableDeclaratorOperation variable } =>
                    variable.Symbol,
                ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } =>
                    target.Local,
                _ => null,
            };

        /// <summary>
        /// Checks LINQ calls using the sequence as their source, stopping at projections.
        /// </summary>
        /// <param name="value">The sequence expression.</param>
        /// <param name="movable">The unit interface.</param>
        /// <param name="local">The local receiving the sequence for later use, if any.</param>
        /// <returns>Whether the sequence is filtered for units.</returns>
        private static bool SelectsUnits(
            IOperation value,
            INamedTypeSymbol movable,
            out ILocalSymbol local
        )
        {
            local = null;
            while (true)
            {
                while (value.Parent is IConversionOperation or IConditionalAccessOperation)
                {
                    if (
                        value.Parent is IConditionalAccessOperation access
                        && access.Operation == value
                    )
                    {
                        value = access
                            .WhenNotNull.DescendantsAndSelf()
                            .OfType<IConditionalAccessInstanceOperation>()
                            .FirstOrDefault();
                        if (value == null)
                            return false;
                    }
                    else
                        value = value.Parent;
                }
                if (value.Parent is IForEachLoopOperation loop && loop.Collection == value)
                {
                    return loop.LoopControlVariable is IVariableDeclaratorOperation variable
                        && TestsUnitType(loop.Body, variable.Symbol, movable);
                }
                if (
                    value.Parent
                        is not IArgumentOperation
                        {
                            Parameter.Ordinal: 0,
                            Parent: IInvocationOperation call
                        }
                    || call.TargetMethod.ContainingType.ToDisplayString()
                        != "System.Linq.Enumerable"
                )
                {
                    local = StoredLocal(value);
                    return false;
                }
                IMethodSymbol method = call.TargetMethod;
                if (method.Name is "OfType" or "Cast" && IsUnit(method.TypeArguments[0], movable))
                    return true;
                if (
                    call.Arguments.Length > 1
                    && call.Arguments[1].Parameter?.Name == "predicate"
                    && call.Arguments[1].Value
                        is IDelegateCreationOperation
                        {
                            Target: IAnonymousFunctionOperation predicate
                        }
                    && TestsUnitType(predicate.Body, predicate.Symbol.Parameters[0], movable)
                )
                    return true;
                // Stop at projections and scalar results that no longer carry scene nodes.
                ITypeSymbol element = call.Type switch
                {
                    IArrayTypeSymbol array => array.ElementType,
                    INamedTypeSymbol { TypeArguments.Length: 1 } result => result.TypeArguments[0],
                    _ => null,
                };
                if (element?.ToDisplayString() != "Rebellion.SceneGraph.ISceneNode")
                    return false;
                value = call;
            }
        }

        /// <summary>
        /// Matches type tests on the candidate element, ignoring tests of unrelated values.
        /// </summary>
        /// <param name="body">The loop or predicate body.</param>
        /// <param name="element">The loop variable or predicate parameter.</param>
        /// <param name="movable">The unit interface.</param>
        /// <returns>Whether the predicate checks the element for a unit type.</returns>
        private static bool TestsUnitType(
            IOperation body,
            ISymbol element,
            INamedTypeSymbol movable
        )
        {
            foreach (IOperation test in body.DescendantsAndSelf())
            {
                IOperation value = test switch
                {
                    IIsTypeOperation check when IsUnit(check.TypeOperand, movable) =>
                        check.ValueOperand,
                    IIsPatternOperation check when MatchesUnit(check.Pattern, movable) =>
                        check.Value,
                    _ => null,
                };
                ISymbol candidate = value switch
                {
                    IParameterReferenceOperation parameter => parameter.Parameter,
                    ILocalReferenceOperation local => local.Local,
                    _ => null,
                };
                if (SymbolEqualityComparer.Default.Equals(candidate, element))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Checks individual alternatives when a combined pattern narrows to a common base type.
        /// </summary>
        /// <param name="pattern">The pattern applied to the roster element.</param>
        /// <param name="movable">The shared unit interface.</param>
        /// <returns>Whether a branch checks for a unit.</returns>
        private static bool MatchesUnit(IPatternOperation pattern, INamedTypeSymbol movable) =>
            pattern is IBinaryPatternOperation binary
                ? MatchesUnit(binary.LeftPattern, movable)
                    || MatchesUnit(binary.RightPattern, movable)
                : pattern.NarrowedType != null && IsUnit(pattern.NarrowedType, movable);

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
