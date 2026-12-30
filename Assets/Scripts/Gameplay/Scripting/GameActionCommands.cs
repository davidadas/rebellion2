using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Executes authored game actions and their deferred command requests.
    /// </summary>
    public sealed class GameActionCommands : IGameActionExecutor, IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly bool _hasDeferredCommands;
        private readonly MessageCommands _messageCommands;
        private readonly ScriptedDuelActions _duelActions;
        private readonly ScriptedCaptureActions _captureActions;
        private readonly ScriptedUnitActions _unitActions;

        /// <summary>
        /// Raised once for each completed immediate operation that produced results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates a new GameActionCommands.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="provider">Random number provider for stochastic game actions.</param>
        /// <param name="unitFactory">Factory for actions that create runtime units.</param>
        /// <param name="movementCommands">The movement and placement operations.</param>
        /// <param name="planetaryControlCommands">The ownership operations.</param>
        /// <param name="duelCommands">The officer encounter operations.</param>
        /// <param name="messageCommands">The authored message delivery operations.</param>
        public GameActionCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            UnitFactory unitFactory = null,
            MovementCommands movementCommands = null,
            PlanetaryControlCommands planetaryControlCommands = null,
            DuelCommands duelCommands = null,
            MessageCommands messageCommands = null
        )
            : this(
                game,
                provider,
                unitFactory,
                movementCommands,
                planetaryControlCommands,
                duelCommands,
                messageCommands,
                missionParticipants: null,
                blockadeTransitionResolver: null
            ) { }

        /// <summary>
        /// Creates game-action execution with registered mission lifecycle handling.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="provider">Random number provider for stochastic game actions.</param>
        /// <param name="unitFactory">Factory for actions that create runtime units.</param>
        /// <param name="movementCommands">The movement and placement operations.</param>
        /// <param name="planetaryControlCommands">The ownership operations.</param>
        /// <param name="duelCommands">The officer encounter operations.</param>
        /// <param name="messageCommands">The authored message delivery operations.</param>
        /// <param name="missionParticipants">Reconciles participants when a scripted action changes their state.</param>
        /// <param name="blockadeTransitionResolver">Resolves blockade changes after game actions.</param>
        internal GameActionCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            UnitFactory unitFactory,
            MovementCommands movementCommands,
            PlanetaryControlCommands planetaryControlCommands,
            DuelCommands duelCommands,
            MessageCommands messageCommands,
            MissionParticipants missionParticipants,
            BlockadeTransitionResolver blockadeTransitionResolver
        )
        {
            _game = game;
            _provider = provider;
            _hasDeferredCommands =
                movementCommands != null
                || planetaryControlCommands != null
                || duelCommands != null
                || messageCommands != null;
            blockadeTransitionResolver ??= new BlockadeTransitionResolver(game);
            _messageCommands = messageCommands;
            _duelActions = new ScriptedDuelActions(duelCommands);
            _captureActions = new ScriptedCaptureActions(missionParticipants, movementCommands);
            _unitActions = new ScriptedUnitActions(
                unitFactory,
                movementCommands,
                planetaryControlCommands,
                missionParticipants,
                blockadeTransitionResolver
            );
        }

        /// <summary>
        /// Runs an authored action sequence and publishes its completed effects together.
        /// </summary>
        /// <param name="actions">The ordered actions to run.</param>
        /// <param name="evaluation">The bindings and source for the sequence.</param>
        /// <returns>False if the sequence requested a retry before committing.</returns>
        public bool TryExecuteActions(
            IEnumerable<GameAction> actions,
            GameEvaluationContext evaluation
        )
        {
            if (actions == null)
                return false;
            GameActionContext context = Prepare(actions, evaluation);
            List<GameResult> results = Complete(context);
            if (results.Count > 0)
                ResultsProduced?.Invoke(results);
            return !context.RetryRequested;
        }

        /// <summary>
        /// Interprets an action batch, then executes its queued commands in authored order.
        /// </summary>
        /// <param name="actions">The authored action batch.</param>
        /// <param name="evaluation">Bindings, trigger data, and source attribution for this execution.</param>
        /// <returns>Direct results followed by results from deferred command requests.</returns>
        internal List<GameResult> Execute(
            IEnumerable<GameAction> actions,
            GameEvaluationContext evaluation
        )
        {
            return Complete(Prepare(actions, evaluation));
        }

        /// <summary>
        /// Applies direct actions and captures command requests before committing event activation.
        /// </summary>
        /// <param name="actions">The authored action batch.</param>
        /// <param name="evaluation">Bindings, trigger data, and source attribution.</param>
        /// <returns>The prepared execution containing direct results and deferred requests.</returns>
        internal GameActionContext Prepare(
            IEnumerable<GameAction> actions,
            GameEvaluationContext evaluation
        )
        {
            GameActionContext context = new GameActionContext(_game, _provider, evaluation);
            GameActionInterpreter.ExecuteActions(actions, context, this);
            if (context.DeferredOperations.Any(operation => operation.RequiresCommands))
            {
                if (!_hasDeferredCommands)
                    throw new InvalidOperationException(
                        $"{context.Evaluation?.SourceKind ?? "Script"} '{context.Evaluation?.SourceID}' produced deferred work without configured commands."
                    );
            }
            return context;
        }

        /// <summary>
        /// Runs the prepared command requests after their originating activation has been recorded.
        /// </summary>
        /// <param name="context">The prepared direct results and command requests.</param>
        /// <returns>Direct results followed by the completed command consequences.</returns>
        internal List<GameResult> Complete(GameActionContext context)
        {
            if (context.RetryRequested)
                return new List<GameResult>();
            context.CommitEffects();
            if (context.OfficerReservation is EventOfficerReservation reservation)
                _game.EventRuntime.ReserveOfficers(
                    context.Evaluation.SourceEventInstanceID,
                    reservation
                );
            List<GameResult> results = new List<GameResult>(context.Results);
            if (context.DeferredOperations.Count > 0)
            {
                results.AddRange(ExecuteDeferred(context));
            }
            return results;
        }

        /// <summary>
        /// Executes one concrete gameplay effect selected by the shared interpreter.
        /// </summary>
        /// <param name="action">The authored gameplay action.</param>
        /// <param name="context">The current script activation.</param>
        void IGameActionExecutor.Execute(GameAction action, GameActionContext context)
        {
            // Results and deferred commands can be discarded. Direct changes must either
            // register an undo step or prevent the activation from being replayed.
            if (
                action
                is not (
                    null
                    or SetEventVariableAction
                    or ReserveOfficersAction
                    or RevealToFactionAction
                    or SendMessageAction
                    or PlayVideoAction
                    or AddOfficerAction
                    or CreateOffMapLocationAction
                    or SendUnitsAction
                    or EscortCaptivesAction
                )
            )
                context.CommitEffects();

            switch (action)
            {
                case SetEventVariableAction definition:
                    Execute(definition, context);
                    break;
                case ReserveOfficersAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case RevealToFactionAction definition:
                    ScriptedPresentationActions.Execute(definition, context);
                    break;
                case SendMessageAction definition:
                    ScriptedPresentationActions.Execute(definition, context, _messageCommands);
                    break;
                case SetCaptureStatusAction definition:
                    _captureActions.Execute(definition, context);
                    break;
                case ChangeOfficerRatingAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case ApplyOfficerTraitAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case RemoveOfficerTraitAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case IncreaseForceRankAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case SetForceSensitiveAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case SetForceEligibleAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case ApplyOfficerInjuryAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case HealOfficerAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case SetOfficerImagesAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case SetOfficerVoiceSetAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case TriggerDuelAction definition:
                    _duelActions.Execute(definition, context);
                    break;
                case PlayVideoAction definition:
                    ScriptedPresentationActions.Execute(definition, context);
                    break;
                case SetDisplayNameAction definition:
                    ScriptedPresentationActions.Execute(definition, context);
                    break;
                case SetDisplayStatusAction definition:
                    ScriptedPresentationActions.Execute(definition, context);
                    break;
                case ClearDisplayStatusAction definition:
                    ScriptedPresentationActions.Execute(definition, context);
                    break;
                case ChangeRawResourceNodesAction definition:
                    ScriptedPlanetActions.Execute(definition, context);
                    break;
                case ChangeEnergyCapacityAction definition:
                    ScriptedPlanetActions.Execute(definition, context);
                    break;
                case ChangePopularSupportAction definition:
                    ScriptedPlanetActions.Execute(definition, context);
                    break;
                case SetPopularSupportAction definition:
                    ScriptedPlanetActions.Execute(definition, context);
                    break;
                case DamagePlanetResourcesAction definition:
                    ScriptedPlanetActions.Execute(definition, context);
                    break;
                case DestroyUnitsAction definition:
                    _unitActions.Execute(definition, context);
                    break;
                case ChangeOwnerAction definition:
                    _unitActions.Execute(definition, context);
                    break;
                case AddOfficerAction definition:
                    ScriptedOfficerActions.Execute(definition, context);
                    break;
                case PlaceUnitsAction definition:
                    _unitActions.Execute(definition, context);
                    break;
                case SendUnitsAction definition:
                    _unitActions.Execute(definition, context);
                    break;
                case CreateOffMapLocationAction definition:
                    OffMapLocation location = context.Game.CreateOffMapLocation(
                        definition.InstanceID,
                        definition.DisplayName
                    );
                    if (location != null)
                        context.TrackPreparation(() =>
                            context.Game.RemoveEmptyOffMapLocation(location)
                        );
                    break;
                case EscortCaptivesAction definition:
                    _unitActions.Execute(definition, context);
                    break;
                case SetNodeStateAction definition:
                    _unitActions.Execute(definition, context);
                    break;
                case null:
                    throw new NullReferenceException();
                default:
                    throw new InvalidOperationException(
                        $"Unsupported game action '{action.GetType().Name}'."
                    );
            }
        }

        /// <summary>
        /// Applies the authored operation to one event-runtime variable.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(SetEventVariableAction action, GameActionContext context)
        {
            int operand = GameActionNumericValue.ResolveInteger(
                action.Operand,
                action.OperandBinding,
                action.RollInteger,
                context,
                "SetEventVariable",
                "Operand"
            );
            GameEventRuntimeState runtime = context.Game.EventRuntime;
            int previousValue = runtime.GetVariable(action.Key);
            bool existed = runtime.Variables.ContainsKey(action.Key);
            int currentValue = action.Operation switch
            {
                EventVariableOperation.Set => operand,
                EventVariableOperation.Add => checked(previousValue + operand),
                EventVariableOperation.Minimum => Math.Min(previousValue, operand),
                EventVariableOperation.Maximum => Math.Max(previousValue, operand),
                _ => throw new InvalidOperationException(
                    $"Unsupported event variable operation '{action.Operation}'."
                ),
            };
            runtime.SetVariable(action.Key, currentValue);
            context.TrackPreparation(() =>
            {
                if (existed)
                    runtime.SetVariable(action.Key, previousValue);
                else
                    runtime.Variables.Remove(action.Key);
            });
            return;
        }

        /// <summary>
        /// Executes resolved command calls in authored order, retaining per-operation failure containment.
        /// </summary>
        /// <param name="context">The activation containing the queued calls.</param>
        /// <returns>The completed operations' facts, without adding them to action-local evaluation.</returns>
        private List<GameResult> ExecuteDeferred(GameActionContext context)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (var operation in context.DeferredOperations)
            {
                try
                {
                    List<GameResult> produced = operation.Execute(operation.SourceEventInstanceID);
                    if (produced == null)
                        continue;
                    foreach (GameResult result in produced.Where(result => result != null))
                    {
                        if (string.IsNullOrWhiteSpace(result.SourceEventInstanceID))
                            result.SourceEventInstanceID = operation.SourceEventInstanceID;
                        results.Add(result);
                    }
                }
                catch (Exception exception)
                {
                    string eventInstanceID = operation.SourceEventInstanceID ?? "unknown";
                    GameLogger.Log(
                        $"{context.Evaluation?.SourceKind ?? "Event"} '{eventInstanceID}' deferred action '{operation.Name}' failed: {exception}",
                        GameLogger.LogLevel.Error
                    );
                }
            }
            return results;
        }
    }
}
