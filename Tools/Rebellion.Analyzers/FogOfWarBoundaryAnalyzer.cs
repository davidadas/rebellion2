using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Rebellion.Analyzers
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class FogOfWarBoundaryAnalyzer : DiagnosticAnalyzer
    {
        public const string DiscoveryDiagnosticId = "REB0018";
        public const string OddsDiagnosticId = "REB0019";

        private const string _gameRoot = "Rebellion.Game.GameRoot";
        private static readonly DiagnosticDescriptor _discovery = new(
            DiscoveryDiagnosticId,
            "Keep live world discovery out of AI and UI",
            "'{0}' exposes hidden entities. Use the faction view for sightings or the acting faction's own units.",
            "Architecture",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );
        private static readonly DiagnosticDescriptor _odds = new(
            OddsDiagnosticId,
            "Estimate mission odds with faction intelligence",
            "'{0}' needs faction observations. Supply the known planet or observed detector source and skip the estimate when intelligence is unavailable.",
            "Architecture",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(_discovery, _odds);

        /// <summary>
        /// Checks bound calls and references, including aliases, conditional access and delegates.
        /// </summary>
        /// <param name="context">The Roslyn registration context.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterOperationBlockAction(AnalyzeBlock);
        }

        /// <summary>
        /// Follows live values within each AI or UI member, including local aliases, assignments
        /// and loop variables. A local that may hold live data stays suspect across branches.
        /// </summary>
        /// <param name="context">The bound bodies of one member.</param>
        private static void AnalyzeBlock(OperationBlockAnalysisContext context)
        {
            foreach (IOperation block in context.OperationBlocks)
            {
                string path = "/" + block.Syntax.SyntaxTree.FilePath.Replace('\\', '/');
                if (
                    path.IndexOf("/Assets/Scripts/AI/", StringComparison.OrdinalIgnoreCase) < 0
                    && path.IndexOf("/Assets/Scripts/UI/", StringComparison.OrdinalIgnoreCase) < 0
                )
                    continue;

                HashSet<ISymbol> live = new(SymbolEqualityComparer.Default);
                foreach (IOperation operation in block.DescendantsAndSelf())
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    switch (operation)
                    {
                        case IVariableDeclaratorOperation variable
                            when ReadsLiveState(variable.Initializer, live):
                            live.Add(variable.Symbol);
                            break;
                        case ISimpleAssignmentOperation assignment
                            when ReadsLiveState(assignment.Value, live):
                            if (assignment.Target is ILocalReferenceOperation local)
                                live.Add(local.Local);
                            else if (assignment.Target is IParameterReferenceOperation parameter)
                                live.Add(parameter.Parameter);
                            break;
                        case IForEachLoopOperation loop when ReadsLiveState(loop.Collection, live):
                            live.UnionWith(loop.Locals);
                            break;
                        case IInvocationOperation call:
                            if (
                                call.TargetMethod.ContainingType?.Name == "Enumerable"
                                && call.TargetMethod.ContainingType.ToDisplayString()
                                    == "System.Linq.Enumerable"
                                && call.Arguments.Length > 1
                                && ReadsLiveState(call.Arguments[0].Value, live)
                            )
                            {
                                foreach (IArgumentOperation argument in call.Arguments)
                                    if (
                                        argument.Value is IDelegateCreationOperation
                                        {
                                            Target: IAnonymousFunctionOperation lambda
                                        }
                                    )
                                        live.UnionWith(lambda.Symbol.Parameters);
                            }
                            AnalyzeAccess(
                                context,
                                operation,
                                call.TargetMethod,
                                call.Instance,
                                live
                            );
                            break;
                        case IMemberReferenceOperation reference
                            when operation.Parent is not INameOfOperation:
                            AnalyzeAccess(
                                context,
                                operation,
                                reference.Member,
                                reference.Instance,
                                live
                            );
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// Distinguishes access to the entire world from queries that are safe on observed entities.
        /// </summary>
        /// <param name="context">The current member being analyzed.</param>
        /// <param name="operation">The call or reference to check.</param>
        /// <param name="member">The resolved method, field or property.</param>
        /// <param name="receiver">The instance providing the member.</param>
        /// <param name="live">Symbols derived from live entities in this member.</param>
        private static void AnalyzeAccess(
            OperationBlockAnalysisContext context,
            IOperation operation,
            ISymbol member,
            IOperation receiver,
            HashSet<ISymbol> live
        )
        {
            DiagnosticDescriptor rule;
            switch (member.ContainingType?.ToDisplayString())
            {
                case _gameRoot
                    when member
                        is IMethodSymbol { Name: "GetUnrecruitedOfficers", Parameters.Length: 0 }:
                case _gameRoot
                    when member.Name
                        is "Galaxy"
                            or "GetGalaxyMap"
                            or "NodesByInstanceID"
                            or "GetSceneNodesByType"
                            or "GetRegisteredSceneNodesByType"
                            or "GetSceneNodesByInstanceIDs"
                            or "GetSceneNodesByOwnerInstanceID":
                    rule = _discovery;
                    break;
                case "Rebellion.Game.Galaxy.Planet"
                    when member.Name == "SpaceCombatImagePath" || IsFleetAdmission(operation):
                    return;
                case "Rebellion.Game.Factions.Faction"
                    when member.Name
                        is "GetOwnedUnitsByType"
                            or "GetOwnedColonizedPlanets"
                            or "GetAllOwnedManufacturables"
                            or "GetAvailableMissionParticipants":
                case "Rebellion.SceneGraph.ISceneNode"
                or "Rebellion.SceneGraph.BaseSceneNode" when member.Name == "GetChildren":
                case "Rebellion.Game.Units.Fleet":
                case "Rebellion.Game.Galaxy.Planet":
                    if (!ReadsLiveState(receiver, live))
                        return;
                    rule = _discovery;
                    break;
                case "Rebellion.Game.Missions.Mission"
                    when member.Name
                        is "GetObjectiveSuccessProbability"
                            or "GetDisplayedObjectiveSuccessProbability":
                case "Rebellion.Gameplay.MissionQueries"
                    when member.Name
                        is "GetObjectiveSuccessProbability"
                            or "GetMissionOdds"
                            or "GetDisplayedMissionOdds"
                            or "GetOperationalMissionOdds"
                            or "TryGetOperationalMissionOdds"
                            or "GetMissionSuccessUpperBound"
                            or "GetMissionOddsForValidatedMission"
                            or "GetMissionOddsAfterArrival":
                    if (
                        operation is IInvocationOperation invocation
                        && HasObservations(invocation, live)
                    )
                        return;
                    rule = _odds;
                    break;
                default:
                    return;
            }
            context.ReportDiagnostic(
                Diagnostic.Create(
                    rule,
                    operation.Syntax.GetLocation(),
                    member.ContainingType.Name + "." + member.Name
                )
            );
        }

        /// <summary>
        /// Fleet admission revalidates a destination without consulting its population or defenses.
        /// Other child types can depend on ownership, buildings or available energy.
        /// </summary>
        /// <param name="operation">The planet member being read.</param>
        /// <returns>Whether this is the fleet admission check.</returns>
        private static bool IsFleetAdmission(IOperation operation)
        {
            if (
                operation
                is not IInvocationOperation
                {
                    TargetMethod.Name: "CanAcceptChild",
                    Arguments.Length: 1
                } call
            )
                return false;
            IOperation child = call.Arguments[0].Value;
            if (child is IConversionOperation { IsImplicit: true } conversion)
                child = conversion.Operand;
            return child.Type?.ToDisplayString() == "Rebellion.Game.Units.Fleet";
        }

        /// <summary>
        /// Binds observations by parameter so named arguments and optional defaults cannot hide
        /// the use of a live overload. A method group has no bound observation at the call site.
        /// </summary>
        /// <param name="call">The mission estimate to inspect.</param>
        /// <param name="live">Symbols derived from live entities.</param>
        /// <returns>Whether the caller supplied an observation source.</returns>
        private static bool HasObservations(IInvocationOperation call, HashSet<ISymbol> live)
        {
            bool observed = false;
            foreach (IArgumentOperation argument in call.Arguments)
            {
                if (
                    argument.Parameter?.Name
                    is "observedPlanet"
                        or "getObservedPlanet"
                        or "observedDetectorSource"
                )
                {
                    if (
                        argument.ArgumentKind == ArgumentKind.DefaultValue
                        || IsMissing(argument.Value)
                    )
                        return false;
                    observed = true;
                }
                if (ReadsLiveState(argument.Value, live))
                    return false;
            }
            return observed;
        }

        /// <summary>
        /// Detects null placeholders, including one arm of a conditional expression.
        /// </summary>
        /// <param name="value">The observation argument.</param>
        /// <returns>Whether the caller explicitly passes a missing observation.</returns>
        private static bool IsMissing(IOperation value)
        {
            if (value.ConstantValue is { HasValue: true, Value: null })
                return true;
            if (value is IConversionOperation conversion)
                return IsMissing(conversion.Operand);
            return value is IConditionalOperation conditional
                && (IsMissing(conditional.WhenTrue) || IsMissing(conditional.WhenFalse));
        }

        /// <summary>
        /// Checks for authoritative lookups and their aliases inside an expression or callback.
        /// </summary>
        /// <param name="value">The value to inspect.</param>
        /// <param name="live">Symbols derived from live entities.</param>
        /// <returns>Whether this expression can supply live information.</returns>
        private static bool ReadsLiveState(IOperation value, HashSet<ISymbol> live)
        {
            if (value == null)
                return false;
            if (value is IConditionalAccessInstanceOperation)
            {
                for (IOperation child = value; child.Parent != null; child = child.Parent)
                {
                    if (
                        child.Parent is IConditionalAccessOperation access
                        && child == access.WhenNotNull
                    )
                    {
                        value = access.Operation;
                        break;
                    }
                }
            }
            foreach (IOperation operation in value.DescendantsAndSelf())
            {
                if (
                    operation is ILocalReferenceOperation local && live.Contains(local.Local)
                    || operation is IParameterReferenceOperation parameter
                        && live.Contains(parameter.Parameter)
                )
                    return true;
                IMethodSymbol method = operation switch
                {
                    IInvocationOperation call => call.TargetMethod,
                    IMethodReferenceOperation reference => reference.Method,
                    _ => null,
                };
                if (
                    method?.Name
                        is "GetSceneNodeByInstanceID"
                            or "GetFactionByOwnerInstanceID"
                            or "GetFactions"
                    && method.ContainingType.ToDisplayString() == _gameRoot
                )
                    return true;
            }
            return false;
        }
    }
}
