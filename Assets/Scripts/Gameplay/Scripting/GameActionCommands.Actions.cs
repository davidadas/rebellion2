using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay.Scripting
{
    public partial class GameActionCommands
    {
        /// <summary>
        /// Executes one concrete gameplay effect selected by the shared interpreter.
        /// </summary>
        /// <param name="action">The authored gameplay action.</param>
        /// <param name="context">The current script activation.</param>
        public void Execute(GameAction action, GameActionContext context)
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
                    Execute(definition, context);
                    break;
                case RevealToFactionAction definition:
                    Execute(definition, context);
                    break;
                case SendMessageAction definition:
                    Execute(definition, context);
                    break;
                case SetCaptureStatusAction definition:
                    Execute(definition, context);
                    break;
                case ChangeOfficerRatingAction definition:
                    Execute(definition, context);
                    break;
                case ApplyOfficerTraitAction definition:
                    Execute(definition, context);
                    break;
                case RemoveOfficerTraitAction definition:
                    Execute(definition, context);
                    break;
                case IncreaseForceRankAction definition:
                    Execute(definition, context);
                    break;
                case SetForceSensitiveAction definition:
                    Execute(definition, context);
                    break;
                case SetForceEligibleAction definition:
                    Execute(definition, context);
                    break;
                case ApplyOfficerInjuryAction definition:
                    Execute(definition, context);
                    break;
                case HealOfficerAction definition:
                    Execute(definition, context);
                    break;
                case SetOfficerImagesAction definition:
                    Execute(definition, context);
                    break;
                case SetOfficerVoiceSetAction definition:
                    Execute(definition, context);
                    break;
                case TriggerDuelAction definition:
                    Execute(definition, context);
                    break;
                case PlayVideoAction definition:
                    Execute(definition, context);
                    break;
                case SetDisplayNameAction definition:
                    Execute(definition, context);
                    break;
                case SetDisplayStatusAction definition:
                    Execute(definition, context);
                    break;
                case ClearDisplayStatusAction definition:
                    Execute(definition, context);
                    break;
                case ChangeRawResourceNodesAction definition:
                    Execute(definition, context);
                    break;
                case ChangeEnergyCapacityAction definition:
                    Execute(definition, context);
                    break;
                case ChangePopularSupportAction definition:
                    Execute(definition, context);
                    break;
                case SetPopularSupportAction definition:
                    Execute(definition, context);
                    break;
                case DamagePlanetResourcesAction definition:
                    Execute(definition, context);
                    break;
                case DestroyUnitsAction definition:
                    Execute(definition, context);
                    break;
                case ChangeOwnerAction definition:
                    Execute(definition, context);
                    break;
                case AddOfficerAction definition:
                    Execute(definition, context);
                    break;
                case PlaceUnitsAction definition:
                    Execute(definition, context);
                    break;
                case SendUnitsAction definition:
                    Execute(definition, context);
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
                    Execute(definition, context);
                    break;
                case SetNodeStateAction definition:
                    Execute(definition, context);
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
        /// Records an authored video request for presentation after the event result wave settles.
        /// </summary>
        /// <param name="action">The authored video path.</param>
        /// <param name="context">The current event activation.</param>
        private static void Execute(PlayVideoAction action, GameActionContext context)
        {
            if (string.IsNullOrWhiteSpace(action.Path))
                throw new InvalidOperationException("PlayVideo requires a non-empty Path.");

            context.Defer(
                nameof(PlayVideoAction),
                _ => new List<GameResult>
                {
                    new VideoPlaybackRequestedResult
                    {
                        Path = action.Path,
                        Tick = context.Game.CurrentTick,
                    },
                },
                requiresCommands: false
            );
        }

        /// <summary>
        /// Prepares an AI-only officer reservation to commit with the event activation.
        /// </summary>
        /// <param name="action">The reservation's officers and release conditions.</param>
        /// <param name="context">The current event activation.</param>
        private static void Execute(ReserveOfficersAction action, GameActionContext context)
        {
            if (string.IsNullOrWhiteSpace(context.Evaluation?.SourceEventInstanceID))
                throw new InvalidOperationException("ReserveOfficers requires a game event.");
            if (action.Until.Count == 0 || !action.Until.All(IsReservationReleaseCondition))
                throw new InvalidOperationException(
                    "ReserveOfficers requires an Until condition that uses live game state without bindings or random rolls."
                );

            context.OfficerReservation = new EventOfficerReservation
            {
                OfficerInstanceIDs = ResolveOfficers(
                        nameof(ReserveOfficersAction),
                        null,
                        action.Selectors,
                        context
                    )
                    .ConvertAll(officer => officer.InstanceID),
                Until = action.Until,
            };
        }

        /// <summary>
        /// Validates that a release condition can be evaluated independently of its activation.
        /// </summary>
        /// <param name="condition">The condition or group of conditions to validate.</param>
        /// <returns>True when every check can read live game state without consuming randomness.</returns>
        private static bool IsReservationReleaseCondition(GameConditional condition) =>
            condition switch
            {
                AllConditional group => group.Conditionals.All(IsReservationReleaseCondition),
                AnyConditional group => group.Conditionals.All(IsReservationReleaseCondition),
                NotConditional group => group.Conditionals.All(IsReservationReleaseCondition),
                XorConditional group => group.Conditionals.All(IsReservationReleaseCondition),
                EvaluateBindingConditional
                or BindingIncludesUnitConditional
                or RollAgainstPopularSupportConditional
                or null => false,
                HasOfficerRankConditional rank => string.IsNullOrWhiteSpace(rank.OfficerBinding),
                HasParentConditional value => string.IsNullOrEmpty(value.ParentBinding),
                HasBuildingTypeConditional value => string.IsNullOrEmpty(value.PlanetBinding),
                IsOwnedConditional value => string.IsNullOrEmpty(value.PlanetBinding),
                _ => true,
            };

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
        /// Produces current observations of the selected targets for the recipient faction.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(RevealToFactionAction action, GameActionContext context)
        {
            Faction recipient = context.Game.GetFactionByOwnerInstanceID(action.FactionInstanceID);
            bool revealsCategory = action.Category != PlanetIntelligenceCategory.None;
            bool revealsTargets = action.Targets.Count > 0;
            if (revealsCategory == revealsTargets)
                throw new InvalidOperationException(
                    "RevealToFaction requires exactly one intelligence category or target collection."
                );
            if (revealsCategory)
            {
                bool hasPlanetID = !string.IsNullOrWhiteSpace(action.PlanetInstanceID);
                bool hasPlanetBinding = !string.IsNullOrWhiteSpace(action.PlanetBinding);
                if (hasPlanetID == hasPlanetBinding)
                    throw new InvalidOperationException(
                        "Category-based RevealToFaction requires exactly one PlanetInstanceID or PlanetBinding."
                    );
                Planet planet = hasPlanetBinding
                    ? context.Evaluation?.GetBindingReference<Planet>(action.PlanetBinding)
                    : context.Game.GetSceneNodeByInstanceID<Planet>(action.PlanetInstanceID);
                if (planet == null)
                    throw new InvalidOperationException(
                        "Category-based RevealToFaction could not resolve its planet."
                    );
                context.Record(
                    new IntelligenceRevealedResult
                    {
                        Recipient = recipient,
                        Observations = new List<ISceneNode> { planet },
                        Category = action.Category,
                        IncludeDescendants = action.IncludeDescendants,
                        Tick = context.Game.CurrentTick,
                    }
                );
                return;
            }

            List<ISceneNode> observations = action
                .Targets.SelectMany(selector =>
                    GameSelectorResolver.Select(
                        selector,
                        context.Game,
                        context.Random,
                        context.Evaluation
                    )
                )
                .Distinct()
                .ToList();
            if (observations.Count == 0)
                return;

            context.Record(
                new IntelligenceRevealedResult
                {
                    Recipient = recipient,
                    Observations = observations,
                    Tick = context.Game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Resolves the authored references and emits presentation-neutral narrative data.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The dependencies and activation data for this action.</param>
        private void Execute(SendMessageAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            IRandomNumberProvider provider = context.Random;
            ISceneNode subject = !string.IsNullOrWhiteSpace(action.SubjectBinding)
                ? context.Evaluation?.GetBindingReference<ISceneNode>(action.SubjectBinding)
                : game.GetSceneNodeByInstanceID<ISceneNode>(
                    action.SubjectInstanceID,
                    includeDisabled: true
                );
            ISceneNode relatedSubject = !string.IsNullOrWhiteSpace(action.RelatedSubjectBinding)
                ? context.Evaluation?.GetBindingReference<ISceneNode>(action.RelatedSubjectBinding)
                : game.GetSceneNodeByInstanceID<ISceneNode>(
                    action.RelatedSubjectInstanceID,
                    includeDisabled: true
                );
            string recipientID = action.RecipientFactionInstanceID;
            if (!string.IsNullOrWhiteSpace(action.RecipientFactionBinding))
            {
                if (
                    context.Evaluation == null
                    || !context.Evaluation.TryGetBindingReference(
                        action.RecipientFactionBinding,
                        out object boundRecipient
                    )
                )
                    throw new InvalidOperationException(
                        $"SendMessage could not resolve recipient binding '{action.RecipientFactionBinding}'."
                    );

                // A neutralization can have a defender without an attacking faction.
                if (boundRecipient == null)
                    return;

                recipientID = boundRecipient is Faction faction
                    ? faction.InstanceID
                    : boundRecipient as string;
            }
            if (string.IsNullOrWhiteSpace(recipientID))
                throw new InvalidOperationException(
                    "SendMessage requires a recipient faction instance ID or binding."
                );

            Faction recipient = game.GetFactionByOwnerInstanceID(recipientID);
            Planet location = !string.IsNullOrWhiteSpace(action.LocationBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(action.LocationBinding)
                : game.GetSceneNodeByInstanceID<Planet>(
                    action.LocationInstanceID,
                    includeDisabled: true
                );
            if (location == null && subject != null)
                location = subject as Planet ?? subject.GetParentOfType<Planet>();

            string backgroundAudioPath = MessageMediaResolver.Resolve(
                action.BackgroundAudio,
                context
            );
            string imagePath = MessageMediaResolver.Resolve(action.BackgroundImage, context);

            MessageDefinition definition = new MessageDefinition
            {
                MessageType = action.MessageType,
                Subject = action.Subject,
                Body =
                    (action.Body ?? string.Empty)
                    + string.Concat(
                        action
                            .BodySections.Where(section =>
                                section.Conditionals.All(condition =>
                                    GameConditionEvaluator.IsMet(
                                        condition,
                                        game,
                                        context.Evaluation
                                    )
                                )
                            )
                            .Select(section => section.Text)
                    ),
                BackgroundImage =
                    string.IsNullOrWhiteSpace(action.BackgroundImage?.Key)
                    && string.IsNullOrWhiteSpace(imagePath)
                        ? null
                        : new MessageBackgroundImage
                        {
                            Key = action.BackgroundImage?.Key,
                            Path = imagePath,
                        },
                BackgroundAudioPath = backgroundAudioPath,
            };
            string overlayImagePath =
                action.OverlayImage?.Path
                ?? (action.ShowSubjectImage ? (subject as Officer)?.MessageImagePath : null);
            definition.OfficerVoicePath = action.OfficerVoice?.ResolvePath(
                subject as Officer,
                provider
            );
            AdvisorNotification notification = action.AdvisorNotification;
            context.Defer(
                nameof(SendMessageAction),
                sourceEventInstanceID =>
                {
                    return (
                        _messageCommands
                        ?? throw new InvalidOperationException(
                            "Message commands are not configured."
                        )
                    ).DeliverAuthored(
                        definition,
                        recipient,
                        subject,
                        relatedSubject,
                        location,
                        overlayImagePath,
                        notification,
                        sourceEventInstanceID
                    );
                }
            );
        }

        /// <summary>
        /// Applies the authored captivity state to every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(SetCaptureStatusAction action, GameActionContext context)
        {
            var (officers, captorFactionID, captorUnit, offMapCustody) = ResolveCapture(
                action,
                context
            );
            ApplyCaptureStatus(
                officers,
                action,
                captorFactionID,
                captorUnit,
                offMapCustody,
                context
            );
        }

        /// <summary>
        /// Resolves the officers and custodian involved in an authored captivity change.
        /// </summary>
        /// <param name="action">The authored captivity change.</param>
        /// <param name="context">The current activation.</param>
        /// <returns>The affected officers and the resolved custodian.</returns>
        private static (
            List<Officer> Officers,
            string CaptorFactionID,
            Officer CaptorUnit,
            OffMapLocation OffMapCustody
        ) ResolveCapture(SetCaptureStatusAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            string captorFactionID = action.CaptorFactionInstanceID;
            Officer captorUnit = null;
            if (!string.IsNullOrWhiteSpace(action.CaptorUnitInstanceID))
            {
                captorUnit = game.GetSceneNodeByInstanceID<Officer>(action.CaptorUnitInstanceID);
                if (
                    !action.IsCaptured
                    || captorUnit?.IsKilled != false
                    || !string.IsNullOrWhiteSpace(captorFactionID)
                    || !string.IsNullOrWhiteSpace(action.CaptorLocationInstanceID)
                )
                    throw new InvalidOperationException(
                        "SetCaptureStatus requires a valid capturing officer as the sole captor."
                    );
                captorFactionID = captorUnit.GetOwnerInstanceID();
            }
            OffMapLocation offMapCustody = null;
            if (!string.IsNullOrWhiteSpace(action.CaptorLocationInstanceID))
            {
                offMapCustody = game.GetSceneNodeByInstanceID<OffMapLocation>(
                    action.CaptorLocationInstanceID
                );
                if (
                    offMapCustody?.IsPrison != false
                    || !action.IsCaptured
                    || action.CanEscape
                    || !string.IsNullOrWhiteSpace(action.CaptorFactionInstanceID)
                )
                    throw new InvalidOperationException(
                        "Off-map capture requires a valid location as the sole captor and CanEscape=false."
                    );
            }
            if (
                action.IsCaptured
                && offMapCustody == null
                && string.IsNullOrWhiteSpace(captorFactionID)
            )
                throw new InvalidOperationException(
                    "SetCaptureStatus requires a faction, unit, or location when capturing officers."
                );
            if (!action.IsCaptured && !string.IsNullOrWhiteSpace(action.CaptorFactionInstanceID))
                throw new InvalidOperationException(
                    "SetCaptureStatus cannot specify CaptorFactionInstanceID when releasing officers."
                );
            IEnumerable<ISceneNode> selectedNodes = action.Selectors.SelectMany(selector =>
                GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
            );
            if (!string.IsNullOrWhiteSpace(action.OfficerInstanceID))
            {
                Officer officer = game.GetSceneNodeByInstanceID<Officer>(
                    action.OfficerInstanceID,
                    includeDisabled: true
                );
                if (officer == null)
                    throw new InvalidOperationException(
                        $"SetCaptureStatus could not resolve officer '{action.OfficerInstanceID}'."
                    );
                selectedNodes = new ISceneNode[] { officer }.Concat(selectedNodes);
            }
            List<ISceneNode> selected = selectedNodes.Distinct().ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException(
                    "SetCaptureStatus requires an officer or at least one matching selector."
                );
            if (selected.Any(node => node is not Officer))
                throw new InvalidOperationException(
                    "SetCaptureStatus selectors may return only officers."
                );
            if (captorUnit != null && selected.Contains(captorUnit))
                throw new InvalidOperationException("An officer cannot take themselves captive.");
            List<Officer> officers = selected.Cast<Officer>().ToList();
            foreach (Officer officer in officers)
            {
                OffMapLocation location = officer.GetParent() as OffMapLocation;
                if (!action.IsCaptured && location is { IsPrison: true })
                    continue;
                if (location != offMapCustody || location != null && officer.Movement != null)
                    throw new InvalidOperationException(
                        "Off-map captures require every officer to have arrived at the holding location."
                    );
            }

            return (officers, captorFactionID, captorUnit, offMapCustody);
        }

        /// <summary>
        /// Applies resolved captivity changes and records the resulting custody and mission changes.
        /// </summary>
        /// <param name="officers">The officers affected by the change.</param>
        /// <param name="action">The desired custody and injury settings.</param>
        /// <param name="captorFactionID">The faction taking custody.</param>
        /// <param name="captorUnit">The officer taking custody, if specified.</param>
        /// <param name="offMapCustody">The off-map custody location, if specified.</param>
        /// <param name="context">The current activation.</param>
        private void ApplyCaptureStatus(
            IReadOnlyList<Officer> officers,
            SetCaptureStatusAction action,
            string captorFactionID,
            Officer captorUnit,
            OffMapLocation offMapCustody,
            GameActionContext context
        )
        {
            GameRoot game = context.Game;
            List<GameResult> results = new List<GameResult>();
            List<Officer> capturedOfficers = new List<Officer>();
            foreach (Officer officer in officers)
            {
                if (action.IsCaptured)
                {
                    if (action.RollCaptureInjury && officer.IsKilled)
                        continue;

                    if (
                        action.RollCaptureInjury
                        && ((IMovable)officer).GetTransitMovement() == null
                        && Mission.ApplyEvasionInjury(
                            officer,
                            captorUnit,
                            officer.GetParentOfType<Planet>(),
                            game,
                            context.Random,
                            results
                        )
                    )
                        continue;

                    if (
                        !officer.TryCapture(
                            captorFactionID,
                            game.Config?.Captive?.EscapeAttemptInterval,
                            game.CurrentTick,
                            context.Random,
                            action.CanEscape
                        )
                    )
                        continue;

                    capturedOfficers.Add(officer);
                }
                else if (officer.GetParent() is OffMapLocation { IsPrison: true })
                {
                    MovementCommands movement =
                        _movementCommands
                        ?? throw new InvalidOperationException(
                            "Movement commands are not configured."
                        );
                    movement.TryReturnFromPrison(
                        officer,
                        results,
                        context.Evaluation?.SourceEventInstanceID
                    );
                    continue;
                }
                else
                {
                    officer.ReleaseFromCaptivity();
                }

                results.Add(
                    new OfficerCaptureChangedResult
                    {
                        TargetOfficer = officer,
                        IsCaptured = action.IsCaptured,
                        CaptorInstanceID = action.IsCaptured ? captorFactionID : null,
                        CapturingUnit = captorUnit,
                        AllowCustodyWithCapturingUnit = captorUnit != null,
                        ParentAtCapture = action.IsCaptured ? officer.GetParent() : null,
                        Context = (IGameEntity)offMapCustody ?? officer.GetParentOfType<Planet>(),
                        Tick = game.CurrentTick,
                    }
                );
            }
            context.Record(results);
            if (capturedOfficers.Count > 0)
                ReconcileMissionsForCapture(capturedOfficers, context);
        }

        /// <summary>
        /// Sends a settled off-map escort and the people in custody to the selected destination.
        /// </summary>
        /// <param name="action">The authored escort and destination.</param>
        /// <param name="context">The active event context.</param>
        private void Execute(EscortCaptivesAction action, GameActionContext context)
        {
            (List<IMovable> units, List<ContainerNode> destinations) = Resolve(
                action,
                context,
                "EscortCaptives"
            );
            MovementCommands movement =
                _movementCommands
                ?? throw new InvalidOperationException("Movement commands are not configured.");
            List<GameResult> results = new();
            if (
                units.Count != 1
                || units[0] is not Officer officer
                || !movement.TryEscortOffMapCaptives(
                    officer,
                    destinations,
                    action.Release,
                    context.Evaluation?.SourceEventInstanceID,
                    results
                )
            )
            {
                context.StopAfterRejectedAction();
                return;
            }

            context.CommitEffects();
            context.Record(results);
        }

        /// <summary>
        /// Applies the authored rating change to every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(ChangeOfficerRatingAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            int modeCount =
                (hasAmount ? 1 : 0)
                + (action.PercentOfStored.HasValue ? 1 : 0)
                + (action.PercentOfEffective.HasValue ? 1 : 0)
                + (action.PercentOfPositiveGap.HasValue ? 1 : 0);
            if (modeCount != 1)
                throw new InvalidOperationException(
                    "ChangeOfficerRating requires exactly one adjustment value."
                );
            Officer referenceOfficer = null;
            if (action.PercentOfPositiveGap.HasValue)
            {
                referenceOfficer = game.GetSceneNodeByInstanceID<Officer>(
                    action.ReferenceOfficerInstanceID,
                    includeDisabled: true
                );
                if (referenceOfficer == null)
                    throw new InvalidOperationException(
                        $"ChangeOfficerRating could not resolve reference officer '{action.ReferenceOfficerInstanceID}'."
                    );
                if (action.PercentOfPositiveGap.Value < 0 || action.MinimumAmount < 0)
                    throw new InvalidOperationException(
                        "Rating-gap adjustments require non-negative percentage and minimum values."
                    );
            }

            List<Officer> officers = ResolveOfficers(action, context);

            List<GameResult> results = new List<GameResult>();
            foreach (Officer officer in officers)
            {
                int baseValue = officer.GetBaseRating(action.Rating);
                int currentValue = officer.GetEffectiveRating(action.Rating);
                int adjustment = hasAmount
                    ? GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        "ChangeOfficerRating",
                        "Amount"
                    )
                    : (
                        action.PercentOfStored.HasValue
                            ? checked(baseValue * action.PercentOfStored.Value / 100)
                        : action.PercentOfEffective.HasValue
                            ? checked(currentValue * action.PercentOfEffective.Value / 100)
                        : Math.Max(
                            action.MinimumAmount,
                            checked(
                                Math.Max(
                                    0,
                                    referenceOfficer.GetEffectiveRating(action.Rating)
                                        - currentValue
                                )
                                * action.PercentOfPositiveGap.Value
                                / 100
                            )
                        )
                    );
                officer.SetBaseRating(action.Rating, checked(baseValue + adjustment));
            }
            context.Record(results);
        }

        /// <summary>
        /// Grants one event-owned trait to every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(ApplyOfficerTraitAction action, GameActionContext context)
        {
            string sourceID = RequireTraitSource(context, nameof(ApplyOfficerTraitAction));
            foreach (
                Officer officer in ResolveOfficers(
                    nameof(ApplyOfficerTraitAction),
                    action.OfficerInstanceID,
                    action.Selectors,
                    context
                )
            )
            {
                officer.GrantTrait(action.TraitID, sourceID);
            }
        }

        /// <summary>
        /// Removes one event-owned trait from every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(RemoveOfficerTraitAction action, GameActionContext context)
        {
            string sourceID = RequireTraitSource(context, nameof(RemoveOfficerTraitAction));
            foreach (
                Officer officer in ResolveOfficers(
                    nameof(RemoveOfficerTraitAction),
                    action.OfficerInstanceID,
                    action.Selectors,
                    context
                )
            )
            {
                officer.RevokeTrait(action.TraitID, sourceID);
            }
        }

        /// <summary>
        /// Returns the active event identifier that owns a dynamic trait assignment.
        /// </summary>
        /// <param name="context">The current action execution context.</param>
        /// <param name="actionName">The action name used in diagnostics.</param>
        /// <returns>The stable event source identifier.</returns>
        private static string RequireTraitSource(GameActionContext context, string actionName)
        {
            string sourceID = context.Evaluation?.SourceID;
            if (string.IsNullOrWhiteSpace(sourceID))
                throw new InvalidOperationException($"{actionName} requires an execution source.");
            return sourceID;
        }

        /// <summary>
        /// Resolves and validates every officer targeted by this rating change.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        /// <returns>The distinct resolved officers.</returns>
        private static List<Officer> ResolveOfficers(
            ChangeOfficerRatingAction action,
            GameActionContext context
        )
        {
            return ResolveOfficers(
                nameof(ChangeOfficerRatingAction),
                action.OfficerInstanceID,
                action.Selectors,
                context
            );
        }

        /// <summary>
        /// Resolves and validates every officer targeted by an officer action.
        /// </summary>
        /// <param name="actionName">The action name used in diagnostics.</param>
        /// <param name="officerInstanceID">The optional explicitly named officer.</param>
        /// <param name="selectors">The additional authored selectors.</param>
        /// <param name="context">The current action execution context.</param>
        /// <returns>The distinct resolved officers.</returns>
        private static List<Officer> ResolveOfficers(
            string actionName,
            string officerInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context
        )
        {
            GameRoot game = context.Game;
            IEnumerable<ISceneNode> selected = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).SelectMany(selector =>
                GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
            );
            if (!string.IsNullOrWhiteSpace(officerInstanceID))
            {
                Officer explicitOfficer = game.GetSceneNodeByInstanceID<Officer>(
                    officerInstanceID,
                    includeDisabled: true
                );
                if (explicitOfficer == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve officer '{officerInstanceID}'."
                    );
                selected = new ISceneNode[] { explicitOfficer }.Concat(selected);
            }

            List<ISceneNode> nodes = selected.Distinct().ToList();
            if (nodes.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires an officer or a matching selector."
                );
            if (nodes.Any(node => node is not Officer))
                throw new InvalidOperationException(
                    $"{actionName} selectors may return only officers."
                );
            return nodes.Cast<Officer>().ToList();
        }

        /// <summary>
        /// Applies an authored Force increase, preserving signed percentage arithmetic.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(IncreaseForceRankAction action, GameActionContext context)
        {
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            int modeCount =
                (hasAmount ? 1 : 0)
                + (action.PercentOfStored.HasValue ? 1 : 0)
                + (action.PercentOfEffective.HasValue ? 1 : 0)
                + (action.PercentOfPositiveGap.HasValue ? 1 : 0);
            if (modeCount != 1)
                throw new InvalidOperationException(
                    "IncreaseForceRank requires exactly one increase value."
                );
            if (
                action.Amount is <= 0
                || action.PercentOfStored is <= 0
                || action.PercentOfEffective is <= 0
                || action.PercentOfPositiveGap is <= 0
            )
                throw new InvalidOperationException(
                    "IncreaseForceRank values must be greater than zero."
                );
            if (action.MinimumAmount < 0)
                throw new InvalidOperationException(
                    "IncreaseForceRank MinimumAmount cannot be negative."
                );

            GameRoot game = context.Game;
            Officer referenceOfficer = null;
            if (action.PercentOfPositiveGap.HasValue)
            {
                referenceOfficer = game.GetSceneNodeByInstanceID<Officer>(
                    action.ReferenceOfficerInstanceID,
                    includeDisabled: true
                );
                if (referenceOfficer == null)
                    throw new InvalidOperationException(
                        $"IncreaseForceRank could not resolve reference officer '{action.ReferenceOfficerInstanceID}'."
                    );
            }

            IEnumerable<ISceneNode> selected = action.Selectors.SelectMany(selector =>
                GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
            );
            if (!string.IsNullOrWhiteSpace(action.OfficerInstanceID))
            {
                Officer explicitOfficer = game.GetSceneNodeByInstanceID<Officer>(
                    action.OfficerInstanceID,
                    includeDisabled: true
                );
                if (explicitOfficer == null)
                    throw new InvalidOperationException(
                        $"IncreaseForceRank could not resolve officer '{action.OfficerInstanceID}'."
                    );
                selected = new ISceneNode[] { explicitOfficer }.Concat(selected);
            }

            List<Officer> officers = selected.Distinct().OfType<Officer>().ToList();
            if (officers.Count == 0)
                throw new InvalidOperationException(
                    "IncreaseForceRank requires an officer or a matching selector."
                );
            if (selected.Any(node => node is not Officer))
                throw new InvalidOperationException(
                    "IncreaseForceRank selectors may return only officers."
                );

            foreach (Officer officer in officers)
            {
                int stored = officer.ForceValue;
                int effective = officer.ForceRank;
                int increase = hasAmount
                    ? GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        "IncreaseForceRank",
                        "Amount"
                    )
                    : (
                        action.PercentOfStored.HasValue
                            ? checked(stored * action.PercentOfStored.Value / 100)
                        : action.PercentOfEffective.HasValue
                            ? checked(effective * action.PercentOfEffective.Value / 100)
                        : Math.Max(
                            action.MinimumAmount,
                            checked(
                                Math.Max(0, referenceOfficer.ForceRank - effective)
                                * action.PercentOfPositiveGap.Value
                                / 100
                            )
                        )
                    );
                if (hasAmount && increase <= 0)
                    throw new InvalidOperationException(
                        $"IncreaseForceRank calculated no increase for '{officer.InstanceID}'."
                    );
                if (increase == 0)
                    continue;
                officer.ForceValue = checked(stored + increase);
                context.Record(
                    new ForceExperienceResult
                    {
                        Officer = officer,
                        ExperienceGained = increase,
                        PreviousForceRank = effective,
                        CurrentForceRank = officer.ForceRank,
                        Tick = game.CurrentTick,
                    }
                );
            }
            return;
        }

        /// <summary>
        /// Marks the configured officer as Force-sensitive without revealing that potential.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(SetForceSensitiveAction action, GameActionContext context)
        {
            Officer officer = context.Game.GetSceneNodeByInstanceID<Officer>(
                action.OfficerInstanceID,
                includeDisabled: true
            );
            if (officer == null)
                throw new InvalidOperationException(
                    $"SetForceSensitive could not resolve officer '{action.OfficerInstanceID}'."
                );
            officer.IsForceSensitive = true;
            return;
        }

        /// <summary>
        /// Reveals and initializes an officer's existing latent Force potential once.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(SetForceEligibleAction action, GameActionContext context)
        {
            Officer officer = context.Game.GetSceneNodeByInstanceID<Officer>(
                action.OfficerInstanceID,
                includeDisabled: true
            );
            if (officer == null)
                throw new InvalidOperationException(
                    $"SetForceEligible could not resolve officer '{action.OfficerInstanceID}'."
                );
            if (!officer.IsForceSensitive)
                throw new InvalidOperationException(
                    $"SetForceEligible requires Force-sensitive officer '{action.OfficerInstanceID}'."
                );
            if (officer.IsForceEligible)
                return;

            officer.IsForceEligible = true;
            officer.InitializeForceValue(context.Random);
            context.Record(
                new OfficerForceEligibilityChangedResult
                {
                    Officer = officer,
                    Tick = context.Game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Resolves and applies an authored injury amount to every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(ApplyOfficerInjuryAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            bool hasLegacyRange = action.MinimumInjury.HasValue || action.MaximumInjury.HasValue;
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            if (hasLegacyRange == hasAmount)
                throw new InvalidOperationException(
                    "ApplyOfficerInjury requires exactly one legacy injury range or amount source."
                );
            if (
                hasLegacyRange
                && (
                    !action.MinimumInjury.HasValue
                    || !action.MaximumInjury.HasValue
                    || action.MinimumInjury.Value < 0
                    || action.MaximumInjury.Value < action.MinimumInjury.Value
                )
            )
                throw new InvalidOperationException(
                    "ApplyOfficerInjury requires a valid non-negative inclusive injury range."
                );

            List<GameResult> results = new List<GameResult>();
            foreach (
                Officer officer in ResolveOfficers(
                    nameof(ApplyOfficerInjuryAction),
                    action.OfficerInstanceID,
                    action.Selectors,
                    context
                )
            )
            {
                int injury = hasLegacyRange
                    ? context.Random.NextInt(
                        action.MinimumInjury.Value,
                        checked(action.MaximumInjury.Value + 1)
                    )
                    : GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        "ApplyOfficerInjury",
                        "Amount"
                    );
                if (!hasLegacyRange && injury <= 0)
                    throw new InvalidOperationException(
                        "ApplyOfficerInjury requires a positive amount."
                    );

                officer.ApplyInjury(injury, game.Config.Recovery.MaxInjuryPoints);
                if (officer.InjuryPoints > 0)
                    PersonnelCommands.RelieveCommand(officer, game.CurrentTick, results);
                results.Add(
                    new OfficerInjuryChangedResult
                    {
                        Officer = officer,
                        ParentAtInjury = officer.GetParent(),
                        Severity = injury,
                        Tick = game.CurrentTick,
                    }
                );
            }
            context.Record(results);
        }

        /// <summary>
        /// Removes the authored amount of injury from every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(HealOfficerAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            List<GameResult> results = new List<GameResult>();
            foreach (
                Officer officer in ResolveOfficers(
                    nameof(HealOfficerAction),
                    action.OfficerInstanceID,
                    action.Selectors,
                    context
                )
            )
            {
                int amount = GameActionNumericValue.ResolveInteger(
                    action.Amount,
                    action.AmountBinding,
                    action.RollInteger,
                    context,
                    "HealOfficer",
                    "Amount"
                );
                if (amount <= 0)
                    throw new InvalidOperationException("HealOfficer requires a positive amount.");

                int previousInjury = officer.InjuryPoints;
                officer.Heal(amount);
                if (previousInjury > 0 && officer.InjuryPoints == 0)
                {
                    results.Add(
                        new OfficerInjuryChangedResult
                        {
                            Officer = officer,
                            ParentAtInjury = officer.GetParent(),
                            Severity = 0,
                            Tick = game.CurrentTick,
                        }
                    );
                }
            }
            context.Record(results);
        }

        /// <summary>
        /// Merges authored image paths into the officer's active image set.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(SetOfficerImagesAction action, GameActionContext context)
        {
            bool useBinding = !string.IsNullOrWhiteSpace(action.OfficerBinding);
            if (useBinding == !string.IsNullOrWhiteSpace(action.OfficerInstanceID))
                throw new InvalidOperationException(
                    "SetOfficerImages requires exactly one OfficerInstanceID or OfficerBinding."
                );
            Officer officer = useBinding
                ? context.Evaluation?.GetBindingReference<Officer>(action.OfficerBinding)
                : context.Game.GetSceneNodeByInstanceID<Officer>(
                    action.OfficerInstanceID,
                    includeDisabled: true
                );
            if (officer == null)
                throw new InvalidOperationException(
                    $"SetOfficerImages could not resolve officer '{(useBinding ? action.OfficerBinding : action.OfficerInstanceID)}'."
                );
            officer.ImageSet.MergeFrom(
                new OfficerImageSet
                {
                    DisplayImagePath = action.DisplayImagePath,
                    SmallDisplayImagePath = action.SmallDisplayImagePath,
                    MessageImagePath = action.MessageImagePath,
                    EncyclopediaImagePath = action.EncyclopediaImagePath,
                }
            );
            officer.ApplyImageSet();
            return;
        }

        /// <summary>
        /// Merges authored voice categories into the officer's active voice set.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(SetOfficerVoiceSetAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            Officer officer = game.GetSceneNodeByInstanceID<Officer>(
                action.OfficerInstanceID,
                includeDisabled: true
            );
            if (officer == null)
                throw new InvalidOperationException(
                    $"SetOfficerVoiceSet could not resolve officer '{action.OfficerInstanceID}'."
                );

            officer.VoiceSet.MergeFrom(
                new OfficerVoiceSet
                {
                    OrderPaths = action.Order,
                    PersonnelArrivedPaths = action.PersonnelArrived,
                    MissionSuccessPaths = action.MissionSuccess,
                    MissionFailurePaths = action.MissionFailure,
                    MissionAbortPaths = action.MissionAbort,
                    ReleasedPaths = action.Released,
                    RecoveredPaths = action.Recovered,
                    EnemyDetectedPaths = action.EnemyDetected,
                    ForceGrowthPaths = action.ForceGrowth,
                    ForceUserDiscoveredPaths = action.ForceUserDiscovered,
                    TraitorDiscoveredPaths = action.TraitorDiscovered,
                    RescueAttemptPaths = action.RescueAttempt,
                    RescueOrderPaths = action.RescueOrder,
                    ForceDiscoveryReportPaths = action.ForceDiscoveryReport,
                }
            );
            return;
        }

        /// <summary>
        /// Requests duels among the selected mission participants.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(TriggerDuelAction action, GameActionContext context)
        {
            if (action.Combatants?.Count > 0)
            {
                ExecuteSelectedDuels(action, context);
                return;
            }

            GameRoot game = context.Game;
            Officer first = game.GetSceneNodeByInstanceID<Officer>(action.FirstOfficerInstanceID);
            Officer second = game.GetSceneNodeByInstanceID<Officer>(action.SecondOfficerInstanceID);
            if (first == null || second == null)
                throw new InvalidOperationException(
                    $"TriggerDuel could not resolve officers '{action.FirstOfficerInstanceID}' and '{action.SecondOfficerInstanceID}'."
                );

            if (context.Evaluation?.TriggerResult is MissionCompletedResult completion)
            {
                bool firstParticipated = completion.Participants.Contains(first);
                bool secondParticipated = completion.Participants.Contains(second);
                if (firstParticipated == secondParticipated)
                    throw new InvalidOperationException(
                        "TriggerDuel requires exactly one configured officer to participate in the triggering mission."
                    );
                if (secondParticipated)
                    (first, second) = (second, first);
            }

            string imagePath = action.ImagePath;
            string audioPath = action.AudioPath;
            context.Defer(
                nameof(TriggerDuelAction),
                sourceEventInstanceID =>
                    (
                        _duelCommands
                        ?? throw new InvalidOperationException("Duel commands are not configured.")
                    ).Resolve(first, second, imagePath, audioPath, sourceEventInstanceID)
            );
        }

        /// <summary>
        /// Resolves selector-authored combatants and queues their encounter sequence.
        /// </summary>
        /// <param name="action">The selector-authored duel action.</param>
        /// <param name="context">The current activation.</param>
        private void ExecuteSelectedDuels(TriggerDuelAction action, GameActionContext context)
        {
            List<IMissionParticipant> combatants = new List<IMissionParticipant>();
            foreach (GameSelector selector in action.Combatants)
            {
                foreach (
                    ISceneNode selected in GameSelectorResolver.Select(
                        selector,
                        context.Game,
                        context.Random,
                        context.Evaluation
                    )
                )
                {
                    if (selected is not IMissionParticipant participant)
                        throw new InvalidOperationException(
                            $"TriggerDuel selector '{selector.GetType().Name}' selected unsupported '{selected.GetType().Name}'."
                        );
                    if (!combatants.Contains(participant))
                        combatants.Add(participant);
                }
            }

            IReadOnlyCollection<IMissionParticipant> triggeringParticipants =
                GetTriggerParticipants(context.Evaluation?.TriggerResult);
            if (triggeringParticipants.Count > 0)
            {
                combatants = combatants
                    .Where(triggeringParticipants.Contains)
                    .Concat(
                        combatants.Where(participant =>
                            !triggeringParticipants.Contains(participant)
                        )
                    )
                    .ToList();
            }

            string imagePath = action.ImagePath;
            string audioPath = action.AudioPath;
            context.Defer(
                nameof(TriggerDuelAction),
                sourceEventInstanceID =>
                    ResolveSelectedDuels(combatants, imagePath, audioPath, sourceEventInstanceID)
            );
        }

        /// <summary>
        /// Resolves enough pairings for every eligible selected participant to fight, reusing the
        /// healthiest eligible opponent when one side has more combatants.
        /// </summary>
        /// <param name="combatants">The selected combatants in deterministic priority order.</param>
        /// <param name="imagePath">The image accompanying each duel report.</param>
        /// <param name="audioPath">The audio accompanying each duel report.</param>
        /// <param name="sourceEventInstanceID">The event that initiated the encounter.</param>
        /// <returns>The ordered encounter consequences.</returns>
        private List<GameResult> ResolveSelectedDuels(
            IReadOnlyList<IMissionParticipant> combatants,
            string imagePath,
            string audioPath,
            string sourceEventInstanceID
        )
        {
            DuelCommands commands =
                _duelCommands
                ?? throw new InvalidOperationException("Duel commands are not configured.");
            List<GameResult> results = new List<GameResult>();
            HashSet<IMissionParticipant> fought = new HashSet<IMissionParticipant>();

            foreach (IMissionParticipant combatant in combatants)
            {
                if (fought.Contains(combatant) || !DuelResolver.IsEligible(combatant))
                    continue;

                IMissionParticipant opponent = combatants
                    .Where(candidate => candidate != combatant)
                    .Where(candidate => DuelResolver.CanResolveDuel(combatant, candidate))
                    .OrderBy(candidate => fought.Contains(candidate) ? 1 : 0)
                    .ThenByDescending(GetDuelHealth)
                    .ThenByDescending(candidate => candidate.GetEffectiveRating(SkillRating.Combat))
                    .ThenBy(candidate => candidate.GetInstanceID(), StringComparer.Ordinal)
                    .FirstOrDefault();
                if (opponent == null)
                    continue;

                results.AddRange(
                    commands.Resolve(
                        combatant,
                        opponent,
                        imagePath,
                        audioPath,
                        sourceEventInstanceID
                    )
                );
                fought.Add(combatant);
                fought.Add(opponent);
            }

            return results;
        }

        /// <summary>
        /// Returns the actual participants carried by a mission lifecycle trigger.
        /// </summary>
        /// <param name="result">The triggering simulation result.</param>
        /// <returns>The mission participants, or an empty collection for other triggers.</returns>
        private static IReadOnlyCollection<IMissionParticipant> GetTriggerParticipants(
            GameResult result
        ) =>
            result switch
            {
                MissionStartedResult started => started.Participants,
                MissionCompletedResult completed => completed.Participants,
                _ => Array.Empty<IMissionParticipant>(),
            };

        /// <summary>
        /// Returns a stable health score used when an already-engaged opponent must fight again.
        /// </summary>
        /// <param name="participant">The eligible participant.</param>
        /// <returns>A higher value for a healthier participant.</returns>
        private static int GetDuelHealth(IMissionParticipant participant) =>
            participant is Officer officer ? -officer.InjuryPoints : 0;

        /// <summary>
        /// Resolves all authored targets and applies the configured display name.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(SetDisplayNameAction action, GameActionContext context)
        {
            foreach (
                BaseGameEntity target in DisplayActionTargets.ResolveTargets(
                    action.TargetInstanceID,
                    action.Selectors,
                    context,
                    "SetDisplayName"
                )
            )
            {
                if (target is CapitalShip capitalShip)
                    capitalShip.AssignName(action.Name);
                else
                    target.DisplayName = action.Name;
            }
            return;
        }

        /// <summary>
        /// Resolves all authored targets and applies the configured status text.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(SetDisplayStatusAction action, GameActionContext context)
        {
            foreach (
                BaseGameEntity target in DisplayActionTargets.ResolveTargets(
                    action.TargetInstanceID,
                    action.Selectors,
                    context,
                    "SetDisplayStatus"
                )
            )
                target.DisplayStatus = action.Status;
            return;
        }

        /// <summary>
        /// Resolves all authored targets and removes their current status text.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private static void Execute(ClearDisplayStatusAction action, GameActionContext context)
        {
            foreach (
                BaseGameEntity target in DisplayActionTargets.ResolveTargets(
                    action.TargetInstanceID,
                    action.Selectors,
                    context,
                    "ClearDisplayStatus"
                )
            )
                target.DisplayStatus = null;
            return;
        }

        /// <summary>
        /// Applies one signed adjustment to every resolved planet.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        /// <param name="category">The changed planet value's result category.</param>
        /// <param name="getValue">Reads the selected planet value.</param>
        /// <param name="setValue">Writes the selected planet value.</param>
        private static void Execute(
            ChangePlanetValueAction action,
            GameActionContext context,
            PlanetChangeCategory category,
            Func<Planet, int> getValue,
            Action<Planet, int> setValue
        )
        {
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            if ((hasAmount ? 1 : 0) + (action.PercentOfCurrent.HasValue ? 1 : 0) != 1)
                throw new InvalidOperationException(
                    $"{action.GetType().Name} requires exactly one amount or percentage adjustment."
                );

            List<GameResult> results = new List<GameResult>();
            foreach (
                Planet planet in PlanetActionTargets.Resolve(
                    action.PlanetInstanceID,
                    action.PlanetBinding,
                    action.Selectors,
                    context,
                    action.GetType().Name
                )
            )
            {
                int oldValue = getValue(planet);
                int adjustment = hasAmount
                    ? GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        action.GetType().Name,
                        "Amount"
                    )
                    : checked(oldValue * action.PercentOfCurrent.Value / 100);
                int newValue = Math.Max(0, checked(oldValue + adjustment));
                setValue(planet, newValue);
                results.Add(
                    PlanetActionResults.Create(context.Game, planet, category, oldValue, newValue)
                );
            }
            context.Record(results);
        }

        /// <summary>
        /// Applies the authored support change to every resolved planet.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(ChangePopularSupportAction action, GameActionContext context)
        {
            Faction faction = PopularSupportChange.ResolveFaction(
                context.Game,
                action.FactionInstanceID,
                "ChangePopularSupport"
            );
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            if ((hasAmount ? 1 : 0) + (action.PercentOfCurrent.HasValue ? 1 : 0) != 1)
                throw new InvalidOperationException(
                    "ChangePopularSupport requires exactly one amount or percentage adjustment."
                );

            foreach (
                Planet planet in PlanetActionTargets.Resolve(
                    action.PlanetInstanceID,
                    action.PlanetBinding,
                    action.Selectors,
                    context,
                    "ChangePopularSupport"
                )
            )
            {
                int oldValue = planet.GetPopularSupport(action.FactionInstanceID);
                int adjustment = hasAmount
                    ? GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        "ChangePopularSupport",
                        "Amount"
                    )
                    : checked(oldValue * action.PercentOfCurrent.Value / 100);
                PopularSupportChange.Apply(
                    context,
                    planet,
                    faction,
                    checked(oldValue + adjustment)
                );
            }
        }

        /// <summary>
        /// Sets the authored faction support on every resolved planet.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(SetPopularSupportAction action, GameActionContext context)
        {
            Faction faction = PopularSupportChange.ResolveFaction(
                context.Game,
                action.FactionInstanceID,
                "SetPopularSupport"
            );
            int support = GameActionNumericValue.ResolveInteger(
                action.Support,
                action.SupportBinding,
                action.RollInteger,
                context,
                "SetPopularSupport",
                "Support"
            );
            foreach (
                Planet planet in PlanetActionTargets.Resolve(
                    action.PlanetInstanceID,
                    action.PlanetBinding,
                    action.Selectors,
                    context,
                    "SetPopularSupport"
                )
            )
                PopularSupportChange.Apply(context, planet, faction, support);
        }

        /// <summary>
        /// Randomly reduces planet resources while enforcing the minimum total loss.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        private static void Execute(DamagePlanetResourcesAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            Planet planet = !string.IsNullOrWhiteSpace(action.PlanetBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(action.PlanetBinding)
                : game.GetSceneNodeByInstanceID<Planet>(
                    action.PlanetInstanceID,
                    includeDisabled: true
                );
            if (planet == null)
                throw new InvalidOperationException("DamagePlanetResources requires a planet.");

            double probability = GameActionNumericValue.ResolveDouble(
                action.LossProbabilityPerResource,
                action.ProbabilityBinding,
                action.RollDouble,
                context,
                "DamagePlanetResources",
                "LossProbabilityPerResource"
            );
            if (double.IsNaN(probability) || probability < 0 || probability > 1)
                throw new InvalidOperationException(
                    "DamagePlanetResources.LossProbabilityPerResource must be between zero and one."
                );
            if (action.MinimumTotalLoss < 0)
                throw new InvalidOperationException(
                    "DamagePlanetResources.MinimumTotalLoss cannot be negative."
                );

            int previousRawResourceNodes = planet.NumRawResourceNodes;
            int previousEnergyCapacity = planet.EnergyCapacity;
            int availableResources = previousRawResourceNodes + previousEnergyCapacity;
            if (availableResources == 0)
                return;

            int rawResourceLoss = RollLoss(previousRawResourceNodes, probability, context.Random);
            int energyLoss = RollLoss(previousEnergyCapacity, probability, context.Random);
            int requiredLoss = Math.Min(action.MinimumTotalLoss, availableResources);
            int remainingRequiredLoss = requiredLoss - rawResourceLoss - energyLoss;
            if (remainingRequiredLoss > 0)
            {
                int additionalRawResourceLoss = Math.Min(
                    remainingRequiredLoss,
                    previousRawResourceNodes - rawResourceLoss
                );
                rawResourceLoss += additionalRawResourceLoss;
                remainingRequiredLoss -= additionalRawResourceLoss;
                energyLoss += Math.Min(remainingRequiredLoss, previousEnergyCapacity - energyLoss);
            }

            planet.NumRawResourceNodes = previousRawResourceNodes - rawResourceLoss;
            planet.EnergyCapacity = previousEnergyCapacity - energyLoss;
            context.Record(
                PlanetActionResults.Create(
                    game,
                    planet,
                    PlanetChangeCategory.RawMaterial,
                    previousRawResourceNodes,
                    planet.NumRawResourceNodes
                )
            );
            context.Record(
                PlanetActionResults.Create(
                    game,
                    planet,
                    PlanetChangeCategory.Energy,
                    previousEnergyCapacity,
                    planet.EnergyCapacity
                )
            );
        }

        /// <summary>
        /// Counts successful independent loss rolls for one planet resource.
        /// </summary>
        /// <param name="available">The number of resource points available to lose.</param>
        /// <param name="probability">The normalized loss probability per resource point.</param>
        /// <param name="provider">The random-number provider used for the roll.</param>
        /// <returns>The number of resource points lost.</returns>
        private static int RollLoss(
            int available,
            double probability,
            IRandomNumberProvider provider
        )
        {
            int loss = 0;
            for (int index = 0; index < available; index++)
            {
                if (provider.NextDouble() < probability)
                    loss++;
            }
            return loss;
        }

        /// <summary>
        /// Deletes every unit selected by the authored unit selectors.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(DestroyUnitsAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            if (action.Selectors.Count == 0)
                throw new InvalidOperationException("DestroyUnits requires at least one selector.");
            HashSet<ISceneNode> selected = action
                .Selectors.SelectMany(selector =>
                    GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
                )
                .ToHashSet();
            new FleetCommands(game).RerouteIncomingShips(
                selected.OfType<Fleet>().Where(fleet => !HasSelectedAncestor(fleet, selected)),
                selected
            );
            List<ISceneNode> destroyedRoots = selected
                .Where(unit => !HasSelectedAncestor(unit, selected))
                .ToList();
            Dictionary<Planet, bool> blockadeStates = destroyedRoots
                .Select(root => root as Planet ?? root.GetParentOfType<Planet>())
                .Where(planet => planet != null)
                .Distinct()
                .ToDictionary(
                    planet => planet,
                    planet => BlockadeQueries.IsBlockaded(game, planet)
                );
            List<(ISceneNode Unit, Planet Location)> destroyed = new();

            foreach (ISceneNode root in destroyedRoots)
            {
                ((BaseSceneNode)root).TraverseIncludingDisabled(unit =>
                {
                    if (
                        !selected.Contains(unit)
                        && (
                            unit is Officer
                            || unit is IManufacturable item
                                && item.GetParent() is CapitalShip
                                && item.CanDivertFromCarrier()
                        )
                    )
                        return;

                    destroyed.Add((unit, unit as Planet ?? unit.GetParentOfType<Planet>()));
                });
                game.DeleteNode(root);
            }

            Planet planet = !string.IsNullOrWhiteSpace(action.PlanetBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(action.PlanetBinding)
                : game.GetSceneNodeByInstanceID<Planet>(
                    action.PlanetInstanceID,
                    includeDisabled: true
                );

            List<GameResult> results = destroyed.ConvertAll<GameResult>(
                loss => new UnitDestroyedResult
                {
                    DestroyedObject = loss.Unit,
                    Context = planet,
                    Location = loss.Location,
                    Tick = game.CurrentTick,
                }
            );
            foreach (KeyValuePair<Planet, bool> blockadeState in blockadeStates)
            {
                Planet affectedPlanet = blockadeState.Key;
                if (
                    game.GetSceneNodeByInstanceID<Planet>(
                        affectedPlanet.InstanceID,
                        includeDisabled: true
                    ) == affectedPlanet
                )
                {
                    BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                        affectedPlanet,
                        blockadeState.Value
                    );
                    if (blockade != null)
                        results.Add(blockade);
                }
            }

            context.Record(results);
        }

        /// <summary>
        /// Returns whether another selected node already contains the candidate node.
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <param name="selected">The selected.</param>
        /// <returns>True when the selected ancestor condition is met; otherwise false.</returns>
        private static bool HasSelectedAncestor(ISceneNode unit, HashSet<ISceneNode> selected)
        {
            for (ISceneNode parent = unit.GetParent(); parent != null; parent = parent.GetParent())
            {
                if (selected.Contains(parent))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves exactly one ownership domain and delegates the change to gameplay.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(ChangeOwnerAction action, GameActionContext context)
        {
            bool hasPlanets = action.Planets.Count > 0;
            bool hasUnits = action.Units.Count > 0;
            if (hasPlanets == hasUnits)
                throw new InvalidOperationException(
                    "ChangeOwner requires exactly one of Planets or Units."
                );

            Faction faction = context.Game.GetFactionByOwnerInstanceID(action.FactionInstanceID);
            List<ISceneNode> selected = (hasPlanets ? action.Planets : action.Units)
                .SelectMany(selector =>
                    GameSelectorResolver.Select(
                        selector,
                        context.Game,
                        context.Random,
                        context.Evaluation
                    )
                )
                .Distinct()
                .ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException("ChangeOwner selected no objects.");
            if (hasPlanets && selected.Any(node => node is not Planet))
                throw new InvalidOperationException(
                    "ChangeOwner Planets selectors may only return planets."
                );
            if (hasUnits && selected.Any(node => !IsSupportedUnit(node)))
                throw new InvalidOperationException(
                    "ChangeOwner Units selectors may only return officers, ships, regiments, special forces, or buildings."
                );

            List<Planet> planets = selected.OfType<Planet>().ToList();
            List<ISceneNode> units = hasUnits ? selected : new List<ISceneNode>();
            context.Defer(
                nameof(ChangeOwnerAction),
                _ =>
                    (
                        _planetaryControlCommands
                        ?? throw new InvalidOperationException(
                            "Ownership commands are not configured."
                        )
                    ).ChangeOwnership(faction, planets, units)
            );
        }

        /// <summary>
        /// Returns whether ownership can be transferred for the selected unit type.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <returns>True when the supported unit condition is met; otherwise false.</returns>
        private static bool IsSupportedUnit(ISceneNode node) =>
            node is Officer
            || node is CapitalShip
            || node is Starfighter
            || node is Regiment
            || node is SpecialForces
            || node is Building;

        /// <summary>
        /// Resolves the units and destinations shared by transit-based transfer actions.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <param name="allowUnavailable">Whether a missing dynamic target can be retried.</param>
        /// <returns>The resolved value.</returns>
        private static (List<IMovable> Units, List<ContainerNode> Destinations) Resolve(
            UnitTransferAction action,
            GameActionContext context,
            string actionName,
            bool allowUnavailable = false
        )
        {
            List<IMovable> units = UnitActionTargets.ResolveUnits(
                action.UnitInstanceID,
                action.Units,
                context,
                actionName,
                includeDisabled: true
            );
            List<ContainerNode> destinations = UnitActionTargets.ResolveDestinations(
                action.DestinationInstanceID,
                action.Destination,
                context,
                actionName,
                includeOffMap: true,
                allowUnavailable: allowUnavailable
                    || units.Any(unit => unit.GetParent() is OffMapLocation)
            );
            return (units, destinations);
        }

        /// <summary>
        /// Requests immediate placement of the resolved units at the resolved destination.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(PlaceUnitsAction action, GameActionContext context)
        {
            List<ContainerNode> destinations = UnitActionTargets.ResolveDestinations(
                action.DestinationInstanceID,
                action.Destination,
                context,
                "PlaceUnits"
            );
            List<IMovable> units = UnitActionTargets.ResolveUnits(
                action.UnitInstanceID,
                action.Units,
                context,
                "PlaceUnits",
                allowSpawn: true,
                includeDisabled: true,
                unitFactory: _unitFactory
            );
            if (
                units.Any(unit =>
                    unit is ISceneNode node && node.GetParent() != null && !node.IsActive()
                )
            )
                throw new InvalidOperationException(
                    "PlaceUnits requires existing units to be active."
                );
            context.Defer(
                nameof(PlaceUnitsAction),
                _ =>
                {
                    List<GameResult> results = new();
                    (
                        _movementCommands
                        ?? throw new InvalidOperationException(
                            "Movement commands are not configured."
                        )
                    ).TryPlaceUnits(units, destinations, results);
                    return results;
                }
            );
        }

        /// <summary>
        /// Requests normal transit for the resolved units to the resolved destination.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(SendUnitsAction action, GameActionContext context)
        {
            bool tracksParent = action.Destination.Any(selector => selector is SelectParent);
            bool optionalEscape =
                action.Destination.Count == 1
                && action.Destination[0] is SelectFirst escape
                && escape.Selectors.Count == 1
                && escape.Selectors[0] is SelectEscapeDestinations;
            (List<IMovable> units, List<ContainerNode> destinations) = Resolve(
                action,
                context,
                "SendUnits",
                allowUnavailable: tracksParent || optionalEscape
            );
            if (optionalEscape)
            {
                RemoveOfficerCasualties(units, context);
                if (units.Count == 0 || destinations.Count == 0)
                    return;
            }
            if (
                units.Any(unit =>
                    unit is not ISceneNode node || node.GetParent() == null || !node.IsActive()
                )
            )
                throw new InvalidOperationException(
                    "SendUnits requires active units at a valid scene location."
                );
            if (
                destinations.Any(destination => destination is OffMapLocation)
                || units.Any(unit => unit.GetParent() is OffMapLocation)
            )
            {
                SendViaOffMapLocation(units, destinations, context);
                return;
            }
            Planet scriptedDeparture = null;
            if (!string.IsNullOrWhiteSpace(action.DepartureUnitInstanceID))
            {
                scriptedDeparture = units
                    .OfType<Officer>()
                    .FirstOrDefault(officer => officer.InstanceID == action.DepartureUnitInstanceID)
                    ?.GetParentOfType<Planet>();
                if (scriptedDeparture == null || units.Any(unit => unit is not Officer))
                    throw new InvalidOperationException(
                        "SendUnits DepartureUnitInstanceID requires a selected officer at a planet and an officer-only group."
                    );
            }
            if (tracksParent || optionalEscape)
            {
                MovementCommands movement =
                    _movementCommands
                    ?? throw new InvalidOperationException("Movement commands are not configured.");
                ContainerNode destination = movement.FindAcceptedGroupDestination(
                    units,
                    destinations,
                    scriptedDeparture
                );
                if (destination == null)
                {
                    if (tracksParent)
                        context.StopAfterRejectedAction();
                    return;
                }
                List<GameResult> results = new();
                bool accepted = movement.TryRequestMove(
                    units,
                    new[] { destination },
                    context.Evaluation?.SourceEventInstanceID,
                    results,
                    scriptedDeparture
                );
                if (accepted)
                    context.CommitEffects();
                else if (tracksParent)
                    context.StopAfterRejectedAction();
                context.Record(results);
                return;
            }
            context.Defer(
                nameof(SendUnitsAction),
                sourceEventInstanceID =>
                {
                    List<GameResult> results = new List<GameResult>();
                    (
                        _movementCommands
                        ?? throw new InvalidOperationException(
                            "Movement commands are not configured."
                        )
                    ).TryRequestMove(
                        units,
                        destinations,
                        sourceEventInstanceID,
                        results,
                        scriptedDeparture
                    );
                    return results;
                }
            );
        }

        /// <summary>
        /// Excludes officers killed by prior actions before their results are dispatched.
        /// </summary>
        /// <param name="units">The proposed movement group.</param>
        /// <param name="context">The activation holding the pending casualty results.</param>
        private static void RemoveOfficerCasualties(List<IMovable> units, GameActionContext context)
        {
            HashSet<Officer> killed = context
                .Results.OfType<OfficerKilledResult>()
                .Select(result => result.TargetOfficer)
                .ToHashSet();
            units.RemoveAll(unit => unit is Officer officer && killed.Contains(officer));
        }

        /// <summary>
        /// Starts off-map travel and settles any missions departed along the way.
        /// </summary>
        /// <param name="units">The units requesting movement.</param>
        /// <param name="destinations">The authored destinations in preference order.</param>
        /// <param name="context">The active event context.</param>
        private void SendViaOffMapLocation(
            List<IMovable> units,
            List<ContainerNode> destinations,
            GameActionContext context
        )
        {
            var departedMissions = units
                .OfType<IMissionParticipant>()
                .Where(participant => participant.GetParent() is Mission)
                .GroupBy(participant => (Mission)participant.GetParent())
                .ToList();
            if (departedMissions.Count != 0 && _missionResolver == null)
                throw new InvalidOperationException(
                    "Mission lifecycle commands are not configured."
                );

            MovementCommands movement =
                _movementCommands
                ?? throw new InvalidOperationException("Movement commands are not configured.");
            List<GameResult> results = new();
            if (
                !movement.TryRequestOffMapMove(
                    units,
                    destinations,
                    context.Evaluation?.SourceEventInstanceID,
                    results
                )
            )
            {
                context.StopAfterRejectedAction();
                return;
            }

            context.CommitEffects();
            foreach (var mission in departedMissions)
                _missionResolver.ReconcileMissionDeparture(mission.Key, mission.ToList(), results);
            context.Record(results);
        }

        /// <summary>
        /// Places the officer before subsequent messages resolve their subject. If headquarters
        /// is moving, use an owned colony so the officer never enters hostile territory.
        /// </summary>
        /// <param name="action">The officer and optional fixed arrival planet.</param>
        /// <param name="context">The originating event and its game state.</param>
        private void Execute(AddOfficerAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            Officer template = action.Officer;
            if (
                game.GetSceneNodeByInstanceID<ISceneNode>(template.InstanceID, true) != null
                || game.GetUnrecruitedOfficers()
                    .Any(candidate => candidate.InstanceID == template.InstanceID)
            )
            {
                context.StopAfterRejectedAction(arrivalRejected: true);
                return;
            }

            Officer officer = (Officer)template.CreateCopy(includeModData: false);

            Faction faction = game.GetFactions()
                .FirstOrDefault(f => f.InstanceID == officer.OwnerInstanceID);
            if (faction == null)
            {
                context.StopAfterRejectedAction(arrivalRejected: true);
                return;
            }
            bool useHeadquarters = string.IsNullOrEmpty(action.PlanetInstanceID);
            Planet planet = game.GetSceneNodeByInstanceID<Planet>(
                useHeadquarters ? faction.HQInstanceID : action.PlanetInstanceID
            );
            if (useHeadquarters && planet?.GetOwnerInstanceID() != officer.OwnerInstanceID)
                planet = faction
                    .GetOwnedColonizedPlanets()
                    .OrderBy(candidate => candidate.InstanceID, StringComparer.Ordinal)
                    .FirstOrDefault();
            if (planet?.GetOwnerInstanceID() != officer.OwnerInstanceID)
            {
                context.StopAfterRejectedAction(arrivalRejected: true);
                return;
            }

            context.BeginArrival();
            officer.RollStartingAttributes(context.Random);
            officer.ArrivalFactionInstanceID = officer.OwnerInstanceID;
            game.AttachNode(officer, planet);
            context.TrackPreparation(() => game.DetachNode(officer));
        }

        /// <summary>
        /// Applies the authored local active state to every selected scene node.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        private void Execute(SetNodeStateAction action, GameActionContext context)
        {
            IEnumerable<ISceneNode> selected = action.Selectors.SelectMany(selector =>
                GameSelectorResolver.Select(
                    selector,
                    context.Game,
                    context.Random,
                    context.Evaluation
                )
            );
            ISceneNode explicitNode = string.IsNullOrWhiteSpace(action.InstanceID)
                ? null
                : context.Game.GetSceneNodeByInstanceID<ISceneNode>(
                    action.InstanceID,
                    includeDisabled: true
                );
            if (explicitNode != null)
                selected = new[] { explicitNode }.Concat(selected);
            List<ISceneNode> nodes = selected.Distinct().ToList();
            if (nodes.Count == 0)
                throw new InvalidOperationException(
                    "SetNodeState requires a resolvable node or selector."
                );

            bool enabled = action.State == SceneNodeState.Active;
            nodes.RemoveAll(node => node.IsEnabled == enabled);
            if (!enabled && _missionResolver != null)
            {
                List<IMissionParticipant> assigned = nodes
                    .OfType<IMissionParticipant>()
                    .Where(participant =>
                        participant.GetParent() is Mission mission && mission.GetParent() != null
                    )
                    .ToList();
                if (assigned.Count != 0)
                    context.Record(_missionResolver.DeactivateAssignedParticipants(assigned));
            }

            foreach (ISceneNode node in nodes)
            {
                if (
                    !enabled
                    && node is IMissionParticipant
                    && node.GetParent() is Mission mission
                    && mission.GetParent() != null
                )
                    throw new InvalidOperationException(
                        $"SetNodeState cannot deactivate mission participant "
                            + $"'{node.InstanceID}' on active mission '{mission.InstanceID}'."
                    );

                context.Game.SetNodeEnabled(node, enabled);
                context.Record(
                    new SceneNodeActivationChangedResult
                    {
                        Node = node,
                        IsActive = enabled,
                        Tick = context.Game.CurrentTick,
                    }
                );
            }
            return;
        }

        /// <summary>
        /// Applies the authored adjustment to the planet's raw-resource count.
        /// </summary>
        /// <param name="action">The authored adjustment.</param>
        /// <param name="context">The shared activation state.</param>
        private static void Execute(
            ChangeRawResourceNodesAction action,
            GameActionContext context
        ) =>
            Execute(
                action,
                context,
                PlanetChangeCategory.RawMaterial,
                planet => planet.NumRawResourceNodes,
                (planet, value) => planet.NumRawResourceNodes = value
            );

        /// <summary>
        /// Applies the authored adjustment to the planet's energy capacity.
        /// </summary>
        /// <param name="action">The authored adjustment.</param>
        /// <param name="context">The shared activation state.</param>
        private static void Execute(ChangeEnergyCapacityAction action, GameActionContext context) =>
            Execute(
                action,
                context,
                PlanetChangeCategory.Energy,
                planet => planet.EnergyCapacity,
                (planet, value) => planet.EnergyCapacity = value
            );
    }

    /// <summary>
    /// Validates authored message-media sources and resolves paths supplied by event bindings.
    /// </summary>
    internal static class MessageMediaResolver
    {
        /// <summary>
        /// Resolves one background-image source to its external content path.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="context">The context.</param>
        /// <returns>The resolved value.</returns>
        internal static string Resolve(MessageBackgroundImage image, GameActionContext context)
        {
            if (image == null)
                return null;
            ValidateSource(image);
            if (!string.IsNullOrWhiteSpace(image.Key))
                return null;
            return ResolvePath(image.Path, image.Binding, context);
        }

        /// <summary>
        /// Resolves one background-audio source to its external content path.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="context">The context.</param>
        /// <returns>The resolved value.</returns>
        internal static string Resolve(MessageAudio audio, GameActionContext context)
        {
            if (audio == null)
                return null;
            ValidateSource(audio);
            return ResolvePath(audio.Path, audio.Binding, context);
        }

        /// <summary>
        /// Validates the media choices before the event is saved or installed.
        /// </summary>
        /// <param name="message">The message and its optional media settings.</param>
        internal static void ValidateSources(SendMessageAction message)
        {
            if (message.BackgroundImage != null)
                ValidateSource(message.BackgroundImage);
            if (message.BackgroundAudio != null)
                ValidateSource(message.BackgroundAudio);
            message.OfficerVoice?.ValidateSource();
        }

        /// <summary>
        /// Requires one configured source for a background image.
        /// </summary>
        /// <param name="image">The configured background image.</param>
        private static void ValidateSource(MessageBackgroundImage image)
        {
            int sourceCount =
                (string.IsNullOrWhiteSpace(image.Key) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(image.Path) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(image.Binding) ? 0 : 1);
            if (sourceCount != 1)
                throw new InvalidOperationException(
                    "BackgroundImage requires exactly one of Key, Path, or Binding."
                );
        }

        /// <summary>
        /// Requires one configured source for background audio.
        /// </summary>
        /// <param name="audio">The configured background audio.</param>
        private static void ValidateSource(MessageAudio audio)
        {
            int sourceCount =
                (string.IsNullOrWhiteSpace(audio.Path) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(audio.Binding) ? 0 : 1);
            if (sourceCount != 1)
                throw new InvalidOperationException(
                    "BackgroundAudio requires exactly one of Path or Binding."
                );
        }

        /// <summary>
        /// Resolves either an authored path or a path supplied by an event binding.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="binding">The binding.</param>
        /// <param name="context">The context.</param>
        /// <returns>The resolved path.</returns>
        private static string ResolvePath(string path, string binding, GameActionContext context)
        {
            if (!string.IsNullOrWhiteSpace(path))
                return path;
            if (context.Evaluation?.TryGetBindingReference(binding, out string boundPath) == true)
                return boundPath;
            throw new InvalidOperationException(
                $"Message media could not resolve binding '{binding}'."
            );
        }
    }

    /// <summary>
    /// Resolves canonical game entities targeted by presentation actions.
    /// </summary>
    internal static class DisplayActionTargets
    {
        /// <summary>
        /// Resolves the union of an explicit instance and selector results into unique registered
        /// game entities, failing when the action would mutate no valid target.
        /// </summary>
        /// <param name="targetInstanceID">The target instance id.</param>
        /// <param name="selectors">The selectors.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <returns>The resolved targets.</returns>
        internal static List<BaseGameEntity> ResolveTargets(
            string targetInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName
        )
        {
            IEnumerable<ISceneNode> selected = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).SelectMany(selector =>
                GameSelectorResolver.Select(
                    selector,
                    context.Game,
                    context.Random,
                    context.Evaluation
                )
            );
            if (!string.IsNullOrWhiteSpace(targetInstanceID))
            {
                ISceneNode target = context.Game.GetSceneNodeByInstanceID<ISceneNode>(
                    targetInstanceID,
                    includeDisabled: true
                );
                if (target == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve target '{targetInstanceID}'."
                    );
                selected = new[] { target }.Concat(selected);
            }

            List<ISceneNode> resolved = selected
                .Where(node => node != null)
                .Select(node =>
                    context.Game.GetSceneNodeByInstanceID<ISceneNode>(
                        node.InstanceID,
                        includeDisabled: true
                    )
                )
                .Where(node => node != null)
                .Distinct()
                .ToList();
            if (resolved.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires a resolvable target or selector."
                );
            if (resolved.Any(node => node is not BaseGameEntity))
                throw new InvalidOperationException(
                    $"{actionName} selectors may return only game entities."
                );
            return resolved.Cast<BaseGameEntity>().ToList();
        }
    }

    /// <summary>
    /// Applies faction support changes and records every value affected by rebalancing.
    /// </summary>
    internal static class PopularSupportChange
    {
        /// <summary>
        /// Resolves an explicitly authored faction.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="factionInstanceID">The authored faction instance ID.</param>
        /// <param name="actionName">The XML action name used in validation errors.</param>
        /// <returns>The resolved faction.</returns>
        internal static Faction ResolveFaction(
            GameRoot game,
            string factionInstanceID,
            string actionName
        ) =>
            game.GetFactions().FirstOrDefault(faction => faction.InstanceID == factionInstanceID)
            ?? throw new InvalidOperationException(
                $"{actionName} could not resolve faction '{factionInstanceID}'."
            );

        /// <summary>
        /// Applies support while recording every faction value changed by rebalancing.
        /// </summary>
        /// <param name="context">The current action execution context.</param>
        /// <param name="planet">The planet whose support is changing.</param>
        /// <param name="targetFaction">The faction receiving the authored support value.</param>
        /// <param name="support">The requested support value.</param>
        internal static void Apply(
            GameActionContext context,
            Planet planet,
            Faction targetFaction,
            int support
        )
        {
            Dictionary<string, int> previous = context
                .Game.GetFactions()
                .ToDictionary(
                    faction => faction.InstanceID,
                    faction => planet.GetPopularSupport(faction.InstanceID)
                );
            planet.SetPopularSupport(targetFaction.InstanceID, support);
            foreach (Faction faction in context.Game.GetFactions())
            {
                int oldValue = previous[faction.InstanceID];
                int newValue = planet.GetPopularSupport(faction.InstanceID);
                context.Record(
                    PlanetActionResults.Create(
                        context.Game,
                        planet,
                        PlanetChangeCategory.Loyalty,
                        oldValue,
                        newValue,
                        faction
                    )
                );
            }
        }
    }

    /// <summary>
    /// Creates one standard result describing a changed planet value.
    /// </summary>
    internal static class PlanetActionResults
    {
        /// <summary>
        /// Creates one result when the supplied planet value changed.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="planet">The changed planet.</param>
        /// <param name="category">The category of planet value that changed.</param>
        /// <param name="oldValue">The value before the change.</param>
        /// <param name="newValue">The value after the change.</param>
        /// <param name="faction">The affected faction when the value is faction-specific.</param>
        /// <returns>A change result, or null when the value did not change.</returns>
        internal static PlanetStatChangedResult Create(
            GameRoot game,
            Planet planet,
            PlanetChangeCategory category,
            int oldValue,
            int newValue,
            Faction faction = null
        )
        {
            if (oldValue == newValue)
                return null;
            return new PlanetStatChangedResult
            {
                Planet = planet,
                Faction =
                    faction
                    ?? game.GetFactions()
                        .FirstOrDefault(candidate =>
                            candidate.InstanceID == planet.OwnerInstanceID
                        ),
                Category = category,
                OldValue = oldValue,
                NewValue = newValue,
                Tick = game.CurrentTick,
            };
        }
    }

    /// <summary>
    /// Resolves planet targets shared by explicit planet actions.
    /// </summary>
    internal static class PlanetActionTargets
    {
        /// <summary>
        /// Resolves and validates every directly named, bound, or selected planet.
        /// </summary>
        /// <param name="planetInstanceID">The directly authored planet instance ID.</param>
        /// <param name="planetBinding">The authored planet binding reference.</param>
        /// <param name="selectors">The authored planet selectors.</param>
        /// <param name="context">The current action execution context.</param>
        /// <param name="actionName">The XML action name used in validation errors.</param>
        /// <returns>The distinct resolved planets.</returns>
        internal static List<Planet> Resolve(
            string planetInstanceID,
            string planetBinding,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName
        )
        {
            GameRoot game = context.Game;
            IEnumerable<ISceneNode> selected = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).SelectMany(selector =>
                GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
            );
            Planet explicitPlanet = !string.IsNullOrWhiteSpace(planetBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(planetBinding)
                : game.GetSceneNodeByInstanceID<Planet>(planetInstanceID, includeDisabled: true);
            if (explicitPlanet != null)
                selected = new ISceneNode[] { explicitPlanet }.Concat(selected);
            List<ISceneNode> nodes = selected.Distinct().ToList();
            if (nodes.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires a planet, planet binding, or matching selector."
                );
            if (nodes.Any(node => node is not Planet))
                throw new InvalidOperationException(
                    $"{actionName} selectors may return only planets."
                );
            return nodes.Cast<Planet>().ToList();
        }
    }

    /// <summary>
    /// Resolves canonical movable units and valid destination containers.
    /// </summary>
    internal static class UnitActionTargets
    {
        /// <summary>
        /// Resolves explicit and selected movable units for an action.
        /// </summary>
        /// <param name="unitInstanceID">The unit instance id.</param>
        /// <param name="selectors">The selectors.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <param name="allowSpawn">Whether allow spawn.</param>
        /// <param name="includeDisabled">Whether include disabled.</param>
        /// <param name="unitFactory">The content templates used when spawning is permitted.</param>
        /// <returns>The resolved units.</returns>
        internal static List<IMovable> ResolveUnits(
            string unitInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName,
            bool allowSpawn = false,
            bool includeDisabled = false,
            UnitFactory unitFactory = null
        )
        {
            GameRoot game = context.Game;
            List<GameSelector> sources = (selectors ?? Enumerable.Empty<GameSelector>()).ToList();
            List<ISceneNode> spawned = sources
                .OfType<SpawnUnits>()
                .SelectMany(source =>
                    allowSpawn
                        ? Spawn(source, context, unitFactory)
                        : throw new InvalidOperationException(
                            $"{actionName} cannot use SpawnUnits as a unit source."
                        )
                )
                .ToList();
            IEnumerable<ISceneNode> selected = sources
                .Where(source => source is not SpawnUnits)
                .SelectMany(selector =>
                    GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
                );
            if (!string.IsNullOrWhiteSpace(unitInstanceID))
            {
                ISceneNode direct = includeDisabled
                    ? game.GetSceneNodeByInstanceID<ISceneNode>(
                        unitInstanceID,
                        includeDisabled: true
                    )
                    : game.GetSceneNodeByInstanceID<ISceneNode>(unitInstanceID);
                if (direct == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve unit '{unitInstanceID}'."
                    );
                selected = new[] { direct }.Concat(selected);
            }

            List<ISceneNode> resolved = selected
                .Where(node => node != null)
                .Select(node =>
                    includeDisabled
                        ? game.GetSceneNodeByInstanceID<ISceneNode>(
                            node.InstanceID,
                            includeDisabled: true
                        )
                        : game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID)
                )
                .Where(node => node != null)
                .GroupBy(node => node.InstanceID, StringComparer.Ordinal)
                .Select(group => group.First())
                .Concat(spawned)
                .ToList();
            if (resolved.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires at least one resolvable unit."
                );
            if (resolved.Any(unit => unit is not IMovable))
                throw new InvalidOperationException(
                    $"{actionName} unit selectors may return only movable units."
                );
            return resolved.Cast<IMovable>().ToList();
        }

        /// <summary>
        /// Resolves explicit and selected destination containers for an action.
        /// </summary>
        /// <param name="destinationInstanceID">The destination instance id.</param>
        /// <param name="selectors">The selectors.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <param name="includeOffMap">Whether off-map destinations can be selected.</param>
        /// <param name="allowUnavailable">Whether an empty runtime selection is allowed.</param>
        /// <returns>The resolved destinations.</returns>
        internal static List<ContainerNode> ResolveDestinations(
            string destinationInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName,
            bool includeOffMap = false,
            bool allowUnavailable = false
        )
        {
            GameRoot game = context.Game;
            List<GameSelector> destinationSelectors = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).ToList();
            bool selectFirstAccepted =
                destinationSelectors.Count == 1 && destinationSelectors[0] is SelectFirst;
            IEnumerable<ISceneNode> selected = selectFirstAccepted
                ? GameSelectorResolver.SelectCandidates(
                    ((SelectFirst)destinationSelectors[0]),
                    game,
                    context.Random,
                    context.Evaluation
                )
                : destinationSelectors.SelectMany(selector =>
                    GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
                );
            if (!string.IsNullOrWhiteSpace(destinationInstanceID))
            {
                ISceneNode direct = game.GetSceneNodeByInstanceID<ISceneNode>(
                    destinationInstanceID
                );
                if (direct == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve destination '{destinationInstanceID}'."
                    );
                selected = new[] { direct }.Concat(selected);
            }

            List<ContainerNode> destinations = selected
                .Where(node => node != null)
                .Select(node => game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID))
                .OfType<ContainerNode>()
                .Where(node => node.GetParent() != null || includeOffMap && node is OffMapLocation)
                .GroupBy(node => node.InstanceID, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList();
            if (
                destinations.Count == 0 && !allowUnavailable
                || !selectFirstAccepted && destinations.Count > 1
            )
                throw new InvalidOperationException(
                    $"{actionName} requires exactly one destination or an explicit SelectFirst; resolved {destinations.Count}."
                );
            return destinations;
        }

        /// <summary>
        /// Creates detached runtime units for immediate placement.
        /// </summary>
        /// <param name="action">The authored unit source.</param>
        /// <param name="context">The context.</param>
        /// <param name="unitFactory">The content templates supplying new units.</param>
        /// <returns>The result of spawn.</returns>
        private static IEnumerable<ISceneNode> Spawn(
            SpawnUnits action,
            GameActionContext context,
            UnitFactory unitFactory
        )
        {
            if (unitFactory == null)
                throw new InvalidOperationException(
                    "SpawnUnits requires the active content unit factory."
                );
            if (string.IsNullOrWhiteSpace(action.TypeID) || action.Count < 1)
                throw new InvalidOperationException(
                    "SpawnUnits requires a TypeID and a positive Count."
                );
            context.Game.GetFactionByOwnerInstanceID(action.OwnerFactionInstanceID);

            for (int index = 0; index < action.Count; index++)
            {
                ISceneNode unit = unitFactory.Create(action.TypeID, action.OwnerFactionInstanceID);
                unit.InstanceID = context.Game.GenerateRuntimeIdentifier();
                yield return unit;
            }
        }
    }
}
