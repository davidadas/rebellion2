using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Applies officer reservations, ratings, traits, health and presentation changes.
    /// </summary>
    internal static class ScriptedOfficerActions
    {
        /// <summary>
        /// Prepares an AI-only officer reservation to commit with the event activation.
        /// </summary>
        /// <param name="action">The reservation's officers and release conditions.</param>
        /// <param name="context">The current event activation.</param>
        internal static void Execute(ReserveOfficersAction action, GameActionContext context)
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
                HasParentConditional value => string.IsNullOrEmpty(value.ParentBinding),
                HasBuildingTypeConditional value => string.IsNullOrEmpty(value.PlanetBinding),
                IsOwnedConditional value => string.IsNullOrEmpty(value.PlanetBinding),
                _ => true,
            };

        /// <summary>
        /// Applies the authored rating change to every selected officer.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        internal static void Execute(ChangeOfficerRatingAction action, GameActionContext context)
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
        internal static void Execute(ApplyOfficerTraitAction action, GameActionContext context)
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
        internal static void Execute(RemoveOfficerTraitAction action, GameActionContext context)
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
        internal static void Execute(IncreaseForceRankAction action, GameActionContext context)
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
        internal static void Execute(SetForceSensitiveAction action, GameActionContext context)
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
        internal static void Execute(SetForceEligibleAction action, GameActionContext context)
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
        internal static void Execute(ApplyOfficerInjuryAction action, GameActionContext context)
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
                    new OfficerInjuredResult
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
        internal static void Execute(HealOfficerAction action, GameActionContext context)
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
                        new OfficerInjuredResult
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
        internal static void Execute(SetOfficerImagesAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            Officer officer = game.GetSceneNodeByInstanceID<Officer>(
                action.OfficerInstanceID,
                includeDisabled: true
            );
            if (officer == null)
                throw new InvalidOperationException(
                    $"SetOfficerImages could not resolve officer '{action.OfficerInstanceID}'."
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
        internal static void Execute(SetOfficerVoiceSetAction action, GameActionContext context)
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
        /// Places the officer before subsequent messages resolve their subject. If headquarters
        /// is moving, use an owned colony so the officer never enters hostile territory.
        /// </summary>
        /// <param name="action">The officer and optional fixed arrival planet.</param>
        /// <param name="context">The originating event and its game state.</param>
        internal static void Execute(AddOfficerAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            Officer template = action.Officer;
            if (
                game.GetSceneNodeByInstanceID<ISceneNode>(template.InstanceID, true) != null
                || game.GetUnrecruitedOfficers()
                    .Any(candidate => candidate.InstanceID == template.InstanceID)
            )
            {
                context.StopAfterRejectedTransfer(arrivalRejected: true);
                return;
            }

            Officer officer = (Officer)template.CreateCopy(includeModData: false);

            Faction faction = game.GetFactions()
                .FirstOrDefault(f => f.InstanceID == officer.OwnerInstanceID);
            if (faction == null)
            {
                context.StopAfterRejectedTransfer(arrivalRejected: true);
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
                context.StopAfterRejectedTransfer(arrivalRejected: true);
                return;
            }

            context.BeginArrival();
            officer.RollStartingAttributes(context.Random);
            officer.ArrivalFactionInstanceID = officer.OwnerInstanceID;
            game.AttachNode(officer, planet);
            context.TrackPreparation(() => game.DetachNode(officer));
        }
    }
}
