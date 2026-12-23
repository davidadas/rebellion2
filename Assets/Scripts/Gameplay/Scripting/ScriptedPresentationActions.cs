using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Delivers authored messages, reveals and presentation changes.
    /// </summary>
    internal static class ScriptedPresentationActions
    {
        /// <summary>
        /// Records an authored video request for presentation after the event result wave settles.
        /// </summary>
        /// <param name="action">The authored video path.</param>
        /// <param name="context">The current event activation.</param>
        internal static void Execute(PlayVideoAction action, GameActionContext context)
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
        /// Produces current observations of the selected targets for the recipient faction.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal static void Execute(RevealToFactionAction action, GameActionContext context)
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
        /// <param name="messages">The service for authored message delivery.</param>
        internal static void Execute(
            SendMessageAction action,
            GameActionContext context,
            MessageCommands messages
        )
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
                        messages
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
        /// Resolves all authored targets and applies the configured display name.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal static void Execute(SetDisplayNameAction action, GameActionContext context)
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
        internal static void Execute(SetDisplayStatusAction action, GameActionContext context)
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
        internal static void Execute(ClearDisplayStatusAction action, GameActionContext context)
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
    }
}
