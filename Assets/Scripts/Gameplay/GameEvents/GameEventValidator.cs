using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.GameEvents
{
    /// <summary>
    /// Checks the bindings, schedule and actions of a single event before it enters a campaign.
    /// </summary>
    public static class GameEventValidator
    {
        /// <summary>
        /// Validates one event's schedule, scope, trigger, binding, and action contracts.
        /// </summary>
        /// <param name="gameEvent">The authored definition being loaded or edited.</param>
        /// <exception cref="InvalidOperationException">Thrown when the definition has an invalid contract.</exception>
        public static void ValidateDefinition(GameEvent gameEvent)
        {
            if (string.IsNullOrWhiteSpace(gameEvent.InstanceID))
                throw new InvalidOperationException("Game event instance ID is required.");
            if (gameEvent.MaximumActivations is <= 0)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' MaximumActivations must be positive."
                );
            if ((gameEvent.Triggers.Count > 0 ? 1 : 0) + (gameEvent.Schedule != null ? 1 : 0) != 1)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' requires exactly one schedule or trigger collection."
                );
            ValidateSchedule(gameEvent);
            ValidateScope(gameEvent);
            if (
                gameEvent.MaximumActivations.HasValue
                && gameEvent.MaximumActivations != 1
                && gameEvent.Schedule is GameEventSchedule configuredSchedule
                && !IsRecurring(configuredSchedule)
            )
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' cannot repeat with a one-shot schedule."
                );

            Dictionary<string, Type> aliases = new(StringComparer.Ordinal);
            if (gameEvent.ForEach != null)
                aliases.Add(gameEvent.ForEach.As, typeof(ISceneNode));
            Dictionary<string, Type> sharedTriggerBindings = null;
            foreach (GameTrigger trigger in gameEvent.Triggers)
            {
                ValidateTrigger(gameEvent, trigger);
                Dictionary<string, Type> triggerBindings =
                    GameBindingResolver.ValidateTriggerBindings(
                        trigger,
                        $"Event '{gameEvent.InstanceID}'"
                    );
                if (sharedTriggerBindings == null)
                    sharedTriggerBindings = triggerBindings;
                else if (!HaveSameBindings(sharedTriggerBindings, triggerBindings))
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' must expose the same trigger bindings and value types on every trigger path."
                    );
            }
            foreach (
                KeyValuePair<string, Type> triggerBinding in sharedTriggerBindings
                    ?? new Dictionary<string, Type>()
            )
            {
                if (!aliases.TryAdd(triggerBinding.Key, triggerBinding.Value))
                {
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' has duplicate binding alias '{triggerBinding.Key}'."
                    );
                }
            }

            GameBindingResolver.ValidateBindings(
                gameEvent.Bindings,
                aliases,
                $"Event '{gameEvent.InstanceID}'"
            );
            ValidateActions(gameEvent, gameEvent.Actions, aliases);
        }

        /// <summary>
        /// Validates contracts owned by one authored trigger.
        /// </summary>
        /// <param name="gameEvent">The event that owns the trigger.</param>
        /// <param name="trigger">The trigger to validate.</param>
        private static void ValidateTrigger(GameEvent gameEvent, GameTrigger trigger)
        {
            MissionParticipantFilter participants = trigger switch
            {
                MissionCompletedTrigger completed => completed.Participants,
                MissionStartedTrigger started => started.Participants,
                _ => null,
            };
            ValidateMissionParticipantFilter(gameEvent, participants);
        }

        /// <summary>
        /// Requires a mission-participant selector collection with no activation-time bindings.
        /// </summary>
        /// <param name="gameEvent">The event that owns the participant filter.</param>
        /// <param name="participants">The participant filter to validate.</param>
        private static void ValidateMissionParticipantFilter(
            GameEvent gameEvent,
            MissionParticipantFilter participants
        )
        {
            if (participants == null)
                return;

            if (participants.Selectors == null || participants.Selectors.Count == 0)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' Participants requires a selector collection."
                );

            foreach (GameSelector selector in participants.Selectors)
            {
                (string PlanetBinding, bool IncludeInactive)? properties = selector switch
                {
                    SelectOfficers officers => (officers.PlanetBinding, officers.IncludeInactive),
                    SelectSpecialForces specialForces => (
                        specialForces.PlanetBinding,
                        specialForces.IncludeInactive
                    ),
                    _ => null,
                };
                if (!properties.HasValue)
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' Participants supports only SelectOfficers and SelectSpecialForces."
                    );
                if (!string.IsNullOrWhiteSpace(properties.Value.PlanetBinding))
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' Participants cannot use PlanetBinding."
                    );
                if (properties.Value.IncludeInactive)
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' Participants cannot include inactive units."
                    );
            }
        }

        /// <summary>
        /// Validates action-specific contracts throughout one authored action tree.
        /// </summary>
        /// <param name="gameEvent">The event that owns the actions.</param>
        /// <param name="actions">The actions at the current nesting level.</param>
        /// <param name="aliases">The types available to actions after activation.</param>
        private static void ValidateActions(
            GameEvent gameEvent,
            IEnumerable<GameAction> actions,
            IReadOnlyDictionary<string, Type> aliases
        )
        {
            foreach (GameAction action in actions ?? Enumerable.Empty<GameAction>())
            {
                switch (action)
                {
                    case SendMessageAction message:
                        if (
                            string.IsNullOrWhiteSpace(message.RecipientFactionInstanceID)
                            && string.IsNullOrWhiteSpace(message.RecipientFactionBinding)
                        )
                            throw new InvalidOperationException(
                                "SendMessage requires a recipient faction instance ID or binding."
                            );
                        MessageMediaResolver.ValidateSources(message);
                        ValidateMessageBinding(
                            gameEvent,
                            aliases,
                            message.RecipientFactionBinding,
                            "recipient",
                            isRecipient: true
                        );
                        ValidateMessageBinding(
                            gameEvent,
                            aliases,
                            message.BackgroundImage?.Binding,
                            "background image"
                        );
                        ValidateMessageBinding(
                            gameEvent,
                            aliases,
                            message.BackgroundAudio?.Binding,
                            "background audio"
                        );
                        break;
                    case TriggerDuelAction duel:
                        ValidateTriggerDuelAction(gameEvent, duel);
                        break;
                    case RollOutcomeAction rollOutcome:
                        foreach (RandomOutcome outcome in rollOutcome.Outcomes)
                            ValidateActions(gameEvent, outcome?.Actions, aliases);
                        break;
                    case RollChanceAction rollChance:
                        ValidateActions(gameEvent, rollChance.Actions, aliases);
                        break;
                    case IfAction conditional:
                        ValidateActions(gameEvent, conditional.Actions, aliases);
                        ValidateActions(gameEvent, conditional.Else, aliases);
                        break;
                    case PerformSkillCheckAction skillCheck:
                        ValidateActions(gameEvent, skillCheck.OnSuccess, aliases);
                        ValidateActions(gameEvent, skillCheck.OnFailure, aliases);
                        break;
                }
            }
        }

        /// <summary>
        /// Validates an optional recipient or media binding for a message action.
        /// </summary>
        /// <param name="gameEvent">The event owning the message.</param>
        /// <param name="aliases">The declared binding result types.</param>
        /// <param name="binding">The authored alias.</param>
        /// <param name="field">The message field that consumes the value.</param>
        /// <param name="isRecipient">Whether the field also accepts a faction.</param>
        private static void ValidateMessageBinding(
            GameEvent gameEvent,
            IReadOnlyDictionary<string, Type> aliases,
            string binding,
            string field,
            bool isRecipient = false
        )
        {
            if (string.IsNullOrWhiteSpace(binding))
                return;

            if (
                aliases.TryGetValue(binding, out Type type)
                && (
                    isRecipient
                        ? GameBindingResolver.IsMessageRecipientBinding(type)
                        : GameBindingResolver.IsTextBinding(type)
                )
            )
                return;

            string expected = isRecipient ? "text or a faction" : "text";
            throw new InvalidOperationException(
                $"Event '{gameEvent.InstanceID}' SendMessage {field} binding '{binding}' must refer to a binding that supplies {expected}."
            );
        }

        /// <summary>
        /// Requires one selected participant collection or one complete fixed officer pair.
        /// </summary>
        /// <param name="gameEvent">The event that owns the duel.</param>
        /// <param name="action">The duel action to validate.</param>
        private static void ValidateTriggerDuelAction(GameEvent gameEvent, TriggerDuelAction action)
        {
            bool hasCombatants = action.Combatants?.Count > 0;
            bool hasFirstOfficer = !string.IsNullOrWhiteSpace(action.FirstOfficerInstanceID);
            bool hasSecondOfficer = !string.IsNullOrWhiteSpace(action.SecondOfficerInstanceID);

            if (hasCombatants)
            {
                if (hasFirstOfficer || hasSecondOfficer)
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' TriggerDuel cannot combine Combatants with fixed officer IDs."
                    );
                if (
                    action.Combatants.Any(selector =>
                        selector is not SelectOfficers and not SelectSpecialForces
                    )
                )
                    throw new InvalidOperationException(
                        $"Event '{gameEvent.InstanceID}' TriggerDuel Combatants supports only SelectOfficers and SelectSpecialForces."
                    );
                return;
            }

            if (!hasFirstOfficer || !hasSecondOfficer)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' TriggerDuel requires Combatants or both fixed officer IDs."
                );
        }

        /// <summary>
        /// Validates an optional per-target schedule scope.
        /// </summary>
        /// <param name="gameEvent">The event whose scope is validated.</param>
        private static void ValidateScope(GameEvent gameEvent)
        {
            GameEventScope scope = gameEvent.ForEach;
            if (scope == null)
                return;
            if (string.IsNullOrWhiteSpace(scope.As) || scope.Selectors.Count != 1)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' ForEach requires one selector and a binding alias."
                );
            if (gameEvent.Triggers.Count > 0)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' cannot combine ForEach with result triggers."
                );
            if (gameEvent.Schedule?.Every == null && gameEvent.Schedule?.RandomInterval == null)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' ForEach requires a recurring schedule."
                );
            bool supportsScope = scope.Selectors[0] switch
            {
                SelectPlanets => true,
                SelectOfficers value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectSpecialForces value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectFleets value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectMissions value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectCapitalShips value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectStarfighters value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectRegiments value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectBuildings value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                SelectManufacturingOrders value => string.IsNullOrWhiteSpace(value.PlanetBinding),
                _ => false,
            };
            if (!supportsScope)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' ForEach requires a deterministic node selector without activation bindings."
                );
        }

        /// <summary>
        /// Checks whether two triggers expose the same binding contract.
        /// </summary>
        /// <param name="first">The first binding contract.</param>
        /// <param name="second">The second binding contract.</param>
        /// <returns>True when both contracts expose the same names and value types.</returns>
        private static bool HaveSameBindings(
            IReadOnlyDictionary<string, Type> first,
            IReadOnlyDictionary<string, Type> second
        ) =>
            first.Count == second.Count
            && first.All(pair =>
                second.TryGetValue(pair.Key, out Type valueType) && valueType == pair.Value
            );

        /// <summary>
        /// Validates the immutable scheduling contract for one event before gameplay begins.
        /// </summary>
        /// <param name="gameEvent">The event whose authored schedule is validated.</param>
        private static void ValidateSchedule(GameEvent gameEvent)
        {
            GameEventSchedule schedule = gameEvent.Schedule;
            if (schedule == null)
                return;

            int configuredModes =
                (schedule.At == null ? 0 : 1)
                + (schedule.Every == null ? 0 : 1)
                + (schedule.RandomDelay == null ? 0 : 1)
                + (schedule.RandomInterval == null ? 0 : 1)
                + (schedule.After == null ? 0 : 1)
                + (schedule.AfterAll == null ? 0 : 1)
                + (schedule.AfterAny == null ? 0 : 1);
            if (configuredModes != 1)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' schedule requires exactly one mode."
                );
            if (schedule.At is { Tick: < 0 })
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' At.Tick cannot be negative."
                );
            if (schedule.Every is { Ticks: < 1 })
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' Every.Ticks must be positive."
                );
            if (schedule.Every is { InitialDelayTicks: < 0 })
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' Every.InitialDelayTicks cannot be negative."
                );
            if (
                schedule.RandomDelay != null
                && (
                    schedule.RandomDelay.MinimumTicks < 1
                    || schedule.RandomDelay.MaximumTicks < schedule.RandomDelay.MinimumTicks
                )
            )
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' RandomDelay requires a positive ordered tick range."
                );
            if (
                schedule.RandomInterval != null
                && (
                    schedule.RandomInterval.MinimumTicks < 1
                    || schedule.RandomInterval.MaximumTicks < schedule.RandomInterval.MinimumTicks
                )
            )
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' RandomInterval requires a positive ordered tick range."
                );
            if (schedule.After is { DelayTicks: < 0 })
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' After.DelayTicks cannot be negative."
                );

            AfterEvents dependencies = schedule.AfterAll ?? schedule.AfterAny;
            if (dependencies == null)
                return;
            if (dependencies.DelayTicks < 0 || dependencies.Events.Count == 0)
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' dependent schedule requires events and a nonnegative delay."
                );
            if (
                dependencies.Events.Any(dependency =>
                    string.IsNullOrWhiteSpace(dependency.EventInstanceID)
                )
                || dependencies
                    .Events.Select(dependency => dependency.EventInstanceID)
                    .Distinct(StringComparer.Ordinal)
                    .Count() != dependencies.Events.Count
            )
                throw new InvalidOperationException(
                    $"Event '{gameEvent.InstanceID}' dependent schedule contains a missing or duplicate event ID."
                );
        }

        /// <summary>
        /// Returns whether the authored schedule permits repeated activations.
        /// </summary>
        /// <param name="schedule">The authored schedule.</param>
        /// <returns>Whether a recurring interval is configured.</returns>
        internal static bool IsRecurring(GameEventSchedule schedule) =>
            schedule.Every != null || schedule.RandomInterval != null;
    }
}
