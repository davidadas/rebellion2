using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Matches authored triggers against simulation results and their argument contracts.
    /// </summary>
    public static class GameTriggerMatcher
    {
        /// <summary>
        /// Tests a simulation result against an authored trigger.
        /// </summary>
        /// <param name="definition">The authored trigger and filters.</param>
        /// <param name="result">The existing simulation result.</param>
        /// <param name="game">The campaign supplying thresholds for Force rank transitions.</param>
        /// <returns>Whether the result satisfies the trigger.</returns>
        internal static bool Matches(
            GameTrigger definition,
            GameResult result,
            GameRoot game = null
        ) =>
            definition switch
            {
                PlanetOwnershipChangedTrigger value => Matches(value, result),
                PlanetStatChangedTrigger value => Matches(value, result),
                BlockadeChangedTrigger value => Matches(value, result),
                UprisingStartedTrigger value => Matches(value, result),
                UprisingEndedTrigger value => Matches(value, result),
                IntelligenceRevealedTrigger value => Matches(value, result),
                MaintenanceRequiredTrigger value => Matches(value, result),
                HeadquartersLostTrigger value => Matches(value, result),
                ResearchAdvancedTrigger value => Matches(value, result),
                MissionStartedTrigger value => Matches(value, result),
                MissionCompletedTrigger value => Matches(value, result),
                OfficerCaptureChangedTrigger value => Matches(value, result),
                OfficerKilledTrigger value => Matches(value, result),
                OfficerInjuredTrigger value => Matches(value, result),
                OfficerRecruitedTrigger value => Matches(value, result),
                OfficerRankChangedTrigger value => Matches(value, result),
                ForceRankChangedTrigger value => Matches(
                    value,
                    result,
                    (game ?? throw new ArgumentNullException(nameof(game))).GetConfig().Jedi
                ),
                ForceDiscoveryChangedTrigger value => Matches(value, result),
                UnitOwnershipChangedTrigger value => Matches(value, result),
                UnitCreatedTrigger value => Matches(value, result),
                UnitDestroyedTrigger value => Matches(value, result),
                UnitArrivedTrigger value => Matches(value, result),
                SpaceCombatCompletedTrigger value => Matches(value, result),
                BombardmentCompletedTrigger value => Matches(value, result),
                PlanetaryAssaultCompletedTrigger value => Matches(value, result),
                DuelCompletedTrigger value => Matches(value, result),
                ManufacturingCompletedTrigger value => Matches(value, result),
                null => throw new NullReferenceException(),
                _ => throw new InvalidOperationException(
                    $"Unsupported trigger '{definition.GetType().Name}'."
                ),
            };

        /// <summary>
        /// Returns the result contract selected by an authored trigger.
        /// </summary>
        /// <param name="definition">The authored trigger.</param>
        /// <returns>The existing simulation-result type consumed by the trigger.</returns>
        internal static Type GetResultType(GameTrigger definition) =>
            definition switch
            {
                PlanetOwnershipChangedTrigger => typeof(PlanetOwnershipChangedResult),
                PlanetStatChangedTrigger => typeof(PlanetStatChangedResult),
                BlockadeChangedTrigger => typeof(BlockadeChangedResult),
                UprisingStartedTrigger => typeof(PlanetUprisingStartedResult),
                UprisingEndedTrigger => typeof(PlanetUprisingEndedResult),
                IntelligenceRevealedTrigger => typeof(IntelligenceRevealedResult),
                MaintenanceRequiredTrigger => typeof(MaintenanceRequiredResult),
                HeadquartersLostTrigger => typeof(HeadquartersLostResult),
                ResearchAdvancedTrigger => typeof(ResearchOrderedResult),
                MissionStartedTrigger => typeof(MissionStartedResult),
                MissionCompletedTrigger => typeof(MissionCompletedResult),
                OfficerCaptureChangedTrigger => typeof(OfficerCaptureStateResult),
                OfficerKilledTrigger => typeof(OfficerKilledResult),
                OfficerInjuredTrigger => typeof(OfficerInjuredResult),
                OfficerRecruitedTrigger => typeof(OfficerRecruitedResult),
                OfficerRankChangedTrigger => typeof(CommandKindChangedResult),
                ForceRankChangedTrigger => typeof(ForceProgressionResult),
                ForceDiscoveryChangedTrigger => typeof(ForceDiscoveryResult),
                UnitOwnershipChangedTrigger => typeof(UnitOwnershipChangedResult),
                UnitCreatedTrigger => typeof(GameObjectCreatedResult),
                UnitDestroyedTrigger => typeof(GameObjectDestroyedResult),
                UnitArrivedTrigger => typeof(UnitArrivedResult),
                SpaceCombatCompletedTrigger => typeof(SpaceCombatResult),
                BombardmentCompletedTrigger => typeof(BombardmentResult),
                PlanetaryAssaultCompletedTrigger => typeof(PlanetaryAssaultResult),
                DuelCompletedTrigger => typeof(DuelResult),
                ManufacturingCompletedTrigger => typeof(ManufacturingDeployedResult),
                null => throw new NullReferenceException(),
                _ => throw new InvalidOperationException(
                    $"Unsupported trigger '{definition.GetType().Name}'."
                ),
            };

        /// <summary>
        /// Resolves the declared value type for an authored trigger argument.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="argument">The authored trigger argument name.</param>
        /// <returns>The declared argument type.</returns>
        internal static Type GetBindingType(GameTrigger definition, string argument) =>
            GameTriggerArguments.Get(GetResultType(definition), argument).ValueType;

        /// <summary>
        /// Lists the result arguments that authors can bind for a given trigger.
        /// </summary>
        /// <param name="definition">The trigger identifying the result contract.</param>
        /// <returns>The names and declared value types of the available arguments.</returns>
        public static IReadOnlyDictionary<string, Type> GetBindingArguments(
            GameTrigger definition
        ) => GameTriggerArguments.ForResult(GetResultType(definition));

        /// <summary>
        /// Compares an optional authored instance ID with an actual instance ID.
        /// </summary>
        /// <param name="expected">The optional authored instance ID.</param>
        /// <param name="actual">The actual instance ID.</param>
        /// <returns>True when no value was authored or the instance IDs match.</returns>
        private static bool MatchesInstanceID(string expected, string actual) =>
            string.IsNullOrWhiteSpace(expected)
            || string.Equals(expected, actual, StringComparison.Ordinal);

        /// <summary>
        /// Compares an optional authored source-event ID with a simulation result.
        /// </summary>
        /// <param name="expected">The optional authored source-event ID.</param>
        /// <param name="result">The simulation result.</param>
        /// <returns>True when no source was authored or the source IDs match.</returns>
        private static bool MatchesSource(string expected, GameResult result) =>
            MatchesInstanceID(expected, result?.SourceEventInstanceID);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(PlanetOwnershipChangedTrigger definition, GameResult result) =>
            result is PlanetOwnershipChangedResult changed
            && MatchesInstanceID(definition.PlanetInstanceID, changed.Planet?.InstanceID)
            && MatchesInstanceID(
                definition.PreviousOwnerFactionInstanceID,
                changed.PreviousOwner?.InstanceID
            )
            && MatchesInstanceID(definition.NewOwnerFactionInstanceID, changed.NewOwner?.InstanceID)
            && (!definition.Reason.HasValue || changed.Reason == definition.Reason.Value)
            && MatchesSource(definition.SourceEventInstanceID, changed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(PlanetStatChangedTrigger definition, GameResult result) =>
            result is PlanetStatChangedResult changed
            && MatchesInstanceID(definition.PlanetInstanceID, changed.Planet?.InstanceID)
            && MatchesInstanceID(definition.FactionInstanceID, changed.Faction?.InstanceID)
            && (!definition.Category.HasValue || changed.Category == definition.Category.Value)
            && MatchesSource(definition.SourceEventInstanceID, changed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(BlockadeChangedTrigger definition, GameResult result) =>
            result is BlockadeChangedResult changed
            && MatchesInstanceID(definition.PlanetInstanceID, changed.Planet?.InstanceID)
            && (
                !definition.IsBlockaded.HasValue
                || changed.Blockaded == definition.IsBlockaded.Value
            )
            && MatchesSource(definition.SourceEventInstanceID, changed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(UprisingStartedTrigger definition, GameResult result) =>
            result is PlanetUprisingStartedResult started
            && MatchesInstanceID(definition.PlanetInstanceID, started.Planet?.InstanceID)
            && MatchesInstanceID(
                definition.InstigatorFactionInstanceID,
                started.InstigatorFaction?.InstanceID
            )
            && MatchesSource(definition.SourceEventInstanceID, started);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(UprisingEndedTrigger definition, GameResult result) =>
            result is PlanetUprisingEndedResult ended
            && MatchesInstanceID(definition.PlanetInstanceID, ended.Planet?.InstanceID)
            && MatchesInstanceID(definition.FactionInstanceID, ended.Faction?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, ended);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(IntelligenceRevealedTrigger definition, GameResult result) =>
            result is IntelligenceRevealedResult revealed
            && MatchesInstanceID(
                definition.RecipientFactionInstanceID,
                revealed.Recipient?.InstanceID
            )
            && (
                string.IsNullOrWhiteSpace(definition.ObservationInstanceID)
                || revealed.Observations?.Any(observation =>
                    MatchesInstanceID(definition.ObservationInstanceID, observation?.InstanceID)
                ) == true
            )
            && MatchesSource(definition.SourceEventInstanceID, revealed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(MaintenanceRequiredTrigger definition, GameResult result) =>
            result is MaintenanceRequiredResult required
            && MatchesInstanceID(definition.FactionInstanceID, required.Faction?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, required);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(HeadquartersLostTrigger definition, GameResult result) =>
            result is HeadquartersLostResult lost
            && MatchesInstanceID(definition.PlanetInstanceID, lost.Planet?.InstanceID)
            && MatchesInstanceID(definition.DefenderFactionInstanceID, lost.Defender?.InstanceID)
            && MatchesInstanceID(definition.AttackerFactionInstanceID, lost.Attacker?.InstanceID)
            && (
                !definition.Outcome.HasValue
                || GetHeadquartersLossOutcome(lost) == definition.Outcome.Value
            )
            && MatchesSource(definition.SourceEventInstanceID, lost);

        /// <summary>
        /// Resolves the authored outcome represented by a headquarters-loss result.
        /// </summary>
        /// <param name="result">The headquarters-loss result.</param>
        /// <returns>The corresponding authored outcome.</returns>
        internal static HeadquartersLossOutcome GetHeadquartersLossOutcome(
            HeadquartersLostResult result
        ) =>
            result switch
            {
                HeadquartersCapturedResult => HeadquartersLossOutcome.Captured,
                HeadquartersNeutralizedResult => HeadquartersLossOutcome.Neutralized,
                HeadquartersDestroyedResult => HeadquartersLossOutcome.Destroyed,
                null => throw new ArgumentNullException(nameof(result)),
                _ => throw new InvalidOperationException(
                    $"Unsupported headquarters loss result '{result.GetType().Name}'."
                ),
            };

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(ResearchAdvancedTrigger definition, GameResult result) =>
            result is ResearchOrderedResult advanced
            && MatchesInstanceID(definition.FactionInstanceID, advanced.Faction?.InstanceID)
            && (
                !definition.Discipline.HasValue
                || advanced.Discipline == definition.Discipline.Value
            )
            && MatchesInstanceID(
                definition.TechnologyTypeID,
                advanced.Technology?.Manufacturable?.GetTypeID()
            )
            && MatchesSource(definition.SourceEventInstanceID, advanced);

        /// <summary>
        /// Checks whether a mission satisfies the authored participant filter.
        /// </summary>
        /// <param name="definition">The authored participant filter.</param>
        /// <param name="participants">The mission's actual participants.</param>
        /// <param name="location">The mission location captured by the triggering result.</param>
        /// <returns>True when no filter is authored or at least one participant is selected.</returns>
        private static bool Matches(
            MissionParticipantFilter definition,
            IReadOnlyCollection<IMissionParticipant> participants,
            Planet location
        )
        {
            if (definition == null)
                return true;

            IReadOnlyCollection<GameSelector> selectors = definition.Selectors;
            if (selectors == null || selectors.Count == 0)
                return true;
            return (participants ?? Array.Empty<IMissionParticipant>()).Any(participant =>
                selectors.Any(selector =>
                    GameSelectorResolver.MatchesMissionParticipant(selector, participant, location)
                )
            );
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(MissionCompletedTrigger definition, GameResult result)
        {
            if (result is not MissionCompletedResult completed)
                return false;
            return MatchesInstanceID(definition.MissionTypeID, completed.MissionTypeID)
                && (!definition.Outcome.HasValue || completed.Outcome == definition.Outcome.Value)
                && (
                    !definition.CompletionReason.HasValue
                    || completed.CompletionReason == definition.CompletionReason.Value
                )
                && MatchesInstanceID(
                    definition.SourceEventInstanceID,
                    completed.SourceEventInstanceID
                )
                && (
                    definition.Participants == null
                    || Matches(definition.Participants, completed.Participants, completed.Location)
                );
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(MissionStartedTrigger definition, GameResult result)
        {
            if (result is not MissionStartedResult started)
                return false;
            return MatchesInstanceID(definition.MissionTypeID, started.MissionTypeID)
                && MatchesInstanceID(
                    definition.SourceEventInstanceID,
                    started.SourceEventInstanceID
                )
                && (
                    definition.Participants == null
                    || Matches(definition.Participants, started.Participants, started.Location)
                );
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(OfficerCaptureChangedTrigger definition, GameResult result)
        {
            if (result is not OfficerCaptureStateResult changed)
                return false;
            string officerID = (changed.TargetOfficer ?? changed.CapturedOfficer)?.InstanceID;
            return MatchesInstanceID(definition.OfficerInstanceID, officerID)
                && (
                    !definition.IsCaptured.HasValue
                    || changed.IsCaptured == definition.IsCaptured.Value
                )
                && MatchesSource(definition.SourceEventInstanceID, changed);
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(OfficerKilledTrigger definition, GameResult result) =>
            result is OfficerKilledResult killed
            && MatchesInstanceID(definition.OfficerInstanceID, killed.TargetOfficer?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, killed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(OfficerInjuredTrigger definition, GameResult result) =>
            result is OfficerInjuredResult injured
            && MatchesInstanceID(definition.OfficerInstanceID, injured.Officer?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, injured);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(OfficerRecruitedTrigger definition, GameResult result) =>
            result is OfficerRecruitedResult recruited
            && MatchesInstanceID(definition.OfficerInstanceID, recruited.Officer?.InstanceID)
            && MatchesInstanceID(definition.FactionInstanceID, recruited.Faction?.InstanceID)
            && MatchesInstanceID(definition.PlanetInstanceID, recruited.Planet?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, recruited);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(OfficerRankChangedTrigger definition, GameResult result) =>
            result is CommandKindChangedResult changed
            && changed.Officer != null
            && changed.CommandKind != changed.Detail
            && MatchesInstanceID(definition.OfficerInstanceID, changed.Officer.InstanceID)
            && (
                !definition.PreviousRank.HasValue
                || definition.PreviousRank == (OfficerRank)changed.Detail
            )
            && (!definition.Rank.HasValue || definition.Rank == (OfficerRank)changed.CommandKind)
            && MatchesSource(definition.SourceEventInstanceID, changed);

        /// <summary>
        /// Compares the recorded ranks using campaign thresholds, even if the officer advanced again in the same batch.
        /// </summary>
        /// <param name="definition">The authored filters.</param>
        /// <param name="result">The progression result.</param>
        /// <param name="jedi">The campaign's rank thresholds.</param>
        /// <returns>Whether the officer crossed a matching rank boundary.</returns>
        private static bool Matches(
            ForceRankChangedTrigger definition,
            GameResult result,
            GameConfig.JediConfig jedi
        )
        {
            if (
                result is not ForceProgressionResult changed
                || changed.Officer == null
                || changed.PreviousForceRank == changed.CurrentForceRank
                || !MatchesInstanceID(definition.OfficerInstanceID, changed.Officer.InstanceID)
                || !MatchesSource(definition.SourceEventInstanceID, changed)
            )
                return false;
            ForceRankLabel previous = jedi.GetRankLabel(changed.PreviousForceRank);
            ForceRankLabel current = jedi.GetRankLabel(changed.CurrentForceRank);
            return previous != current
                && (!definition.PreviousRank.HasValue || definition.PreviousRank == previous)
                && (!definition.Rank.HasValue || definition.Rank == current);
        }

        /// <summary>
        /// Matches the officer and discovery phase.
        /// </summary>
        /// <param name="definition">The authored filters.</param>
        /// <param name="result">The discovery result.</param>
        /// <returns>Whether the officer and phase match.</returns>
        private static bool Matches(ForceDiscoveryChangedTrigger definition, GameResult result) =>
            result is ForceDiscoveryResult changed
            && MatchesInstanceID(definition.OfficerInstanceID, changed.Officer?.InstanceID)
            && MatchesInstanceID(definition.DiscovererInstanceID, changed.Discoverer?.InstanceID)
            && (!definition.EventType.HasValue || changed.EventType == definition.EventType.Value)
            && MatchesSource(definition.SourceEventInstanceID, changed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(UnitOwnershipChangedTrigger definition, GameResult result) =>
            result is UnitOwnershipChangedResult changed
            && MatchesInstanceID(definition.UnitInstanceID, changed.Unit?.InstanceID)
            && MatchesInstanceID(
                definition.PreviousOwnerFactionInstanceID,
                changed.PreviousOwner?.InstanceID
            )
            && MatchesInstanceID(definition.NewOwnerFactionInstanceID, changed.NewOwner?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, changed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(UnitCreatedTrigger definition, GameResult result) =>
            result is GameObjectCreatedResult created
            && MatchesInstanceID(definition.UnitInstanceID, created.GameObject?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, created);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(UnitDestroyedTrigger definition, GameResult result) =>
            result is GameObjectDestroyedResult destroyed
            && MatchesInstanceID(definition.UnitInstanceID, destroyed.DestroyedObject?.InstanceID)
            && (!definition.Reason.HasValue || destroyed.Reason == definition.Reason.Value)
            && MatchesSource(definition.SourceEventInstanceID, destroyed);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(UnitArrivedTrigger definition, GameResult result)
        {
            if (result is not UnitArrivedResult arrived)
                return false;
            return MatchesInstanceID(definition.UnitInstanceID, arrived.Unit?.InstanceID)
                && MatchesInstanceID(
                    definition.DestinationInstanceID,
                    arrived.OffMapDestination?.InstanceID ?? arrived.Destination?.InstanceID
                )
                && MatchesInstanceID(
                    definition.SourceEventInstanceID,
                    arrived.SourceEventInstanceID
                );
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(SpaceCombatCompletedTrigger definition, GameResult result) =>
            result is SpaceCombatResult combat
            && MatchesInstanceID(definition.PlanetInstanceID, combat.Planet?.InstanceID)
            && MatchesInstanceID(
                definition.AttackerFactionInstanceID,
                combat.AttackerOwnerInstanceID
            )
            && MatchesInstanceID(
                definition.DefenderFactionInstanceID,
                combat.DefenderOwnerInstanceID
            )
            && (!definition.Winner.HasValue || combat.Winner == definition.Winner.Value)
            && MatchesSource(definition.SourceEventInstanceID, combat);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(BombardmentCompletedTrigger definition, GameResult result) =>
            result is BombardmentResult bombardment
            && MatchesInstanceID(definition.PlanetInstanceID, bombardment.Planet?.InstanceID)
            && MatchesInstanceID(
                definition.AttackerFactionInstanceID,
                bombardment.AttackerOwnerInstanceID
            )
            && MatchesInstanceID(
                definition.DefenderFactionInstanceID,
                bombardment.DefenderOwnerInstanceID
            )
            && (!definition.Type.HasValue || bombardment.Type == definition.Type.Value)
            && (
                !definition.PlanetDestroyed.HasValue
                || bombardment.PlanetDestroyed == definition.PlanetDestroyed.Value
            )
            && MatchesSource(definition.SourceEventInstanceID, bombardment);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(
            PlanetaryAssaultCompletedTrigger definition,
            GameResult result
        ) =>
            result is PlanetaryAssaultResult assault
            && MatchesInstanceID(definition.PlanetInstanceID, assault.Planet?.InstanceID)
            && MatchesInstanceID(
                definition.AttackerFactionInstanceID,
                assault.AttackerOwnerInstanceID
            )
            && MatchesInstanceID(
                definition.DefenderFactionInstanceID,
                assault.DefenderOwnerInstanceID
            )
            && (!definition.Success.HasValue || assault.Success == definition.Success.Value)
            && (
                !definition.BlockedByShields.HasValue
                || assault.BlockedByShields == definition.BlockedByShields.Value
            )
            && MatchesSource(definition.SourceEventInstanceID, assault);

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(DuelCompletedTrigger definition, GameResult result)
        {
            if (result is not DuelResult duel)
                return false;
            return MatchesInstanceID(
                    definition.FirstOfficerInstanceID,
                    duel.EncounteredOfficer?.InstanceID
                )
                && MatchesInstanceID(
                    definition.SecondOfficerInstanceID,
                    duel.OpposingOfficer?.InstanceID
                )
                && MatchesInstanceID(definition.SourceEventInstanceID, duel.SourceEventInstanceID);
        }

        /// <summary>
        /// Checks whether the value matches the required criteria.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="result">The result.</param>
        /// <returns>True when the value matches the required criteria; otherwise false.</returns>
        private static bool Matches(ManufacturingCompletedTrigger definition, GameResult result) =>
            result is ManufacturingDeployedResult completed
            && MatchesInstanceID(definition.FactionInstanceID, completed.Faction?.InstanceID)
            && MatchesInstanceID(definition.UnitInstanceID, completed.DeployedObject?.InstanceID)
            && MatchesInstanceID(definition.LocationInstanceID, completed.Location?.InstanceID)
            && MatchesSource(definition.SourceEventInstanceID, completed);
    }

    /// <summary>
    /// Describes one stable value that a trigger may expose without reflecting over result objects.
    /// </summary>
    internal sealed class GameTriggerArgument
    {
        private readonly Func<GameResult, object> _resolve;

        // Argument Type.
        internal Type ValueType { get; }

        /// <summary>
        /// Initializes a new instance of the GameTriggerArgument class.
        /// </summary>
        /// <param name="valueType">The value type.</param>
        /// <param name="resolve">The resolve.</param>
        private GameTriggerArgument(Type valueType, Func<GameResult, object> resolve)
        {
            ValueType = valueType;
            _resolve = resolve;
        }

        /// <summary>
        /// Resolves the argument value from a matched simulation result.
        /// </summary>
        /// <param name="result">The matched simulation result.</param>
        /// <returns>The exposed argument value.</returns>
        internal object Resolve(GameResult result) => _resolve(result);

        /// <summary>
        /// Creates a strongly typed trigger-argument accessor.
        /// </summary>
        /// <typeparam name="TResult">The supported simulation-result type.</typeparam>
        /// <typeparam name="TValue">The exposed argument type.</typeparam>
        /// <param name="resolve">The function that resolves the argument value.</param>
        /// <returns>The trigger-argument accessor.</returns>
        internal static GameTriggerArgument Create<TResult, TValue>(Func<TResult, TValue> resolve)
            where TResult : GameResult =>
            new GameTriggerArgument(typeof(TValue), result => resolve((TResult)result));
    }

    /// <summary>
    /// Defines the stable arguments exposed by each supported trigger-result contract.
    /// </summary>
    internal static class GameTriggerArguments
    {
        private static readonly IReadOnlyDictionary<(Type, string), GameTriggerArgument> _all =
            Build();

        /// <summary>
        /// Copies the arguments declared for a simulation result type.
        /// </summary>
        /// <param name="resultType">The type of the triggering result.</param>
        /// <returns>The exported arguments for that trigger's result type.</returns>
        internal static IReadOnlyDictionary<string, Type> ForResult(Type resultType) =>
            _all.Where(entry => entry.Key.Item1 == resultType)
                .ToDictionary(
                    entry => entry.Key.Item2,
                    entry => entry.Value.ValueType,
                    StringComparer.Ordinal
                );

        /// <summary>
        /// Resolves a declared trigger argument.
        /// </summary>
        /// <param name="resultType">The simulation-result type.</param>
        /// <param name="argument">The authored argument name.</param>
        /// <returns>The declared trigger argument.</returns>
        internal static GameTriggerArgument Get(Type resultType, string argument)
        {
            if (
                string.IsNullOrWhiteSpace(argument)
                || !_all.TryGetValue((resultType, argument), out GameTriggerArgument value)
            )
                throw new InvalidOperationException(
                    $"Trigger result '{resultType?.Name}' does not expose argument '{argument}'."
                );
            return value;
        }

        /// <summary>
        /// Builds the result-to-argument contracts used by event bindings.
        /// </summary>
        /// <returns>The supported trigger arguments indexed by result type and argument name.</returns>
        private static IReadOnlyDictionary<(Type, string), GameTriggerArgument> Build()
        {
            Dictionary<(Type, string), GameTriggerArgument> arguments = new();
            Add<PlanetOwnershipChangedResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<PlanetOwnershipChangedResult, Faction>(
                arguments,
                "PreviousOwner",
                result => result.PreviousOwner
            );
            Add<PlanetOwnershipChangedResult, Faction>(
                arguments,
                "NewOwner",
                result => result.NewOwner
            );
            Add<PlanetOwnershipChangedResult, PlanetOwnershipChangeReason>(
                arguments,
                "Reason",
                result => result.Reason
            );
            Add<PlanetStatChangedResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<PlanetStatChangedResult, Faction>(arguments, "Faction", result => result.Faction);
            Add<PlanetStatChangedResult, PlanetChangeCategory>(
                arguments,
                "Category",
                result => result.Category
            );
            Add<PlanetStatChangedResult, int>(
                arguments,
                "PreviousValue",
                result => result.OldValue
            );
            Add<PlanetStatChangedResult, int>(arguments, "CurrentValue", result => result.NewValue);
            Add<BlockadeChangedResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<BlockadeChangedResult, Fleet>(
                arguments,
                "BlockadingFleet",
                result => result.BlockadingFleet
            );
            Add<BlockadeChangedResult, bool>(arguments, "IsBlockaded", result => result.Blockaded);
            Add<PlanetUprisingStartedResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<PlanetUprisingStartedResult, Faction>(
                arguments,
                "InstigatorFaction",
                result => result.InstigatorFaction
            );
            Add<PlanetUprisingEndedResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<PlanetUprisingEndedResult, Faction>(arguments, "Faction", result => result.Faction);
            Add<IntelligenceRevealedResult, Faction>(
                arguments,
                "Recipient",
                result => result.Recipient
            );
            Add<IntelligenceRevealedResult, List<ISceneNode>>(
                arguments,
                "Observations",
                result => result.Observations
            );
            Add<MaintenanceRequiredResult, Faction>(arguments, "Faction", result => result.Faction);
            Add<MaintenanceRequiredResult, int>(arguments, "Amount", result => result.Amount);
            Add<HeadquartersLostResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<HeadquartersLostResult, Faction>(arguments, "Defender", result => result.Defender);
            Add<HeadquartersLostResult, Faction>(arguments, "Attacker", result => result.Attacker);
            Add<HeadquartersLostResult, Building>(
                arguments,
                "Headquarters",
                result => (result as HeadquartersDestroyedResult)?.Headquarters
            );
            Add<HeadquartersLostResult, HeadquartersLossOutcome>(
                arguments,
                "Outcome",
                GameTriggerMatcher.GetHeadquartersLossOutcome
            );
            Add<ResearchOrderedResult, Faction>(arguments, "Faction", result => result.Faction);
            Add<ResearchOrderedResult, ResearchDiscipline>(
                arguments,
                "Discipline",
                result => result.Discipline
            );
            Add<ResearchOrderedResult, int>(
                arguments,
                "ResearchOrder",
                result => result.ResearchOrder
            );
            Add<ResearchOrderedResult, int>(arguments, "Capacity", result => result.Capacity);
            Add<ResearchOrderedResult, Technology>(
                arguments,
                "Technology",
                result => result.Technology
            );
            Add<MissionStartedResult, Mission>(arguments, "Mission", result => result.Mission);
            Add<MissionStartedResult, string>(
                arguments,
                "MissionTypeID",
                result => result.MissionTypeID
            );
            Add<MissionStartedResult, Planet>(arguments, "Location", result => result.Location);
            Add<MissionStartedResult, List<IMissionParticipant>>(
                arguments,
                "Participants",
                result => result.Participants
            );
            Add<MissionCompletedResult, Mission>(arguments, "Mission", result => result.Mission);
            Add<MissionCompletedResult, string>(
                arguments,
                "MissionName",
                result => result.MissionName
            );
            Add<MissionCompletedResult, string>(
                arguments,
                "MissionTypeID",
                result => result.MissionTypeID
            );
            Add<MissionCompletedResult, string>(
                arguments,
                "TargetName",
                result => result.TargetName
            );
            Add<MissionCompletedResult, Planet>(arguments, "Location", result => result.Location);
            Add<MissionCompletedResult, ContainerNode>(
                arguments,
                "ReturnDestination",
                result => result.ReturnDestination
            );
            Add<MissionCompletedResult, List<IMissionParticipant>>(
                arguments,
                "Participants",
                result => result.Participants
            );
            Add<MissionCompletedResult, MissionOutcome>(
                arguments,
                "Outcome",
                result => result.Outcome
            );
            Add<MissionCompletedResult, MissionCompletionReason>(
                arguments,
                "CompletionReason",
                result => result.CompletionReason
            );
            Add<MissionCompletedResult, bool>(
                arguments,
                "CanContinue",
                result => result.CanContinue
            );
            Add<OfficerCaptureStateResult, Officer>(
                arguments,
                "Officer",
                result => result.TargetOfficer
            );
            Add<OfficerCaptureStateResult, bool>(
                arguments,
                "IsCaptured",
                result => result.IsCaptured
            );
            Add<OfficerCaptureStateResult, Officer>(
                arguments,
                "LinkedOfficer",
                result => result.LinkedOfficer
            );
            Add<OfficerCaptureStateResult, IGameEntity>(
                arguments,
                "Context",
                result => result.Context
            );
            Add<OfficerKilledResult, Officer>(arguments, "Officer", result => result.TargetOfficer);
            Add<OfficerKilledResult, IGameEntity>(arguments, "Assassin", result => result.Assassin);
            Add<OfficerKilledResult, IGameEntity>(arguments, "Context", result => result.Context);
            Add<OfficerInjuredResult, Officer>(arguments, "Officer", result => result.Officer);
            Add<OfficerInjuredResult, int>(arguments, "Severity", result => result.Severity);
            Add<OfficerRecruitedResult, Officer>(arguments, "Officer", result => result.Officer);
            Add<OfficerRecruitedResult, Faction>(arguments, "Faction", result => result.Faction);
            Add<OfficerRecruitedResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<CommandKindChangedResult, Officer>(arguments, "Officer", result => result.Officer);
            Add<CommandKindChangedResult, OfficerRank>(
                arguments,
                "PreviousRank",
                result => (OfficerRank)result.Detail
            );
            Add<CommandKindChangedResult, OfficerRank>(
                arguments,
                "Rank",
                result => (OfficerRank)result.CommandKind
            );
            Add<ForceProgressionResult, Officer>(arguments, "Officer", result => result.Officer);
            Add<ForceProgressionResult, int>(
                arguments,
                "PreviousForceRank",
                result => result.PreviousForceRank
            );
            Add<ForceProgressionResult, int>(
                arguments,
                "ForceRank",
                result => result.CurrentForceRank
            );
            Add<ForceDiscoveryResult, Officer>(arguments, "Officer", result => result.Officer);
            Add<ForceDiscoveryResult, Officer>(
                arguments,
                "Discoverer",
                result => result.Discoverer
            );
            Add<ForceDiscoveryResult, int>(arguments, "ForceRank", result => result.ForceRank);
            Add<ForceDiscoveryResult, ForceEventType>(
                arguments,
                "EventType",
                result => result.EventType
            );
            Add<UnitOwnershipChangedResult, ISceneNode>(arguments, "Unit", result => result.Unit);
            Add<UnitOwnershipChangedResult, Faction>(
                arguments,
                "PreviousOwner",
                result => result.PreviousOwner
            );
            Add<UnitOwnershipChangedResult, Faction>(
                arguments,
                "NewOwner",
                result => result.NewOwner
            );
            Add<GameObjectCreatedResult, IGameEntity>(
                arguments,
                "Unit",
                result => result.GameObject
            );
            Add<GameObjectDestroyedResult, IGameEntity>(
                arguments,
                "Unit",
                result => result.DestroyedObject
            );
            Add<GameObjectDestroyedResult, IGameEntity>(
                arguments,
                "DestroyedBy",
                result => result.DestroyedBy
            );
            Add<GameObjectDestroyedResult, IGameEntity>(
                arguments,
                "Context",
                result => result.Context
            );
            Add<GameObjectDestroyedResult, UnitDestructionReason>(
                arguments,
                "Reason",
                result => result.Reason
            );
            Add<UnitArrivedResult, IGameEntity>(arguments, "Unit", result => result.Unit);
            Add<UnitArrivedResult, Planet>(arguments, "Destination", result => result.Destination);
            Add<UnitArrivedResult, OffMapLocation>(
                arguments,
                "OffMapDestination",
                result => result.OffMapDestination
            );
            Add<UnitArrivedResult, string>(
                arguments,
                "MovementGroupID",
                result => result.MovementGroupID
            );
            Add<SpaceCombatResult, Fleet>(
                arguments,
                "AttackerFleet",
                result => result.AttackerFleet
            );
            Add<SpaceCombatResult, Fleet>(
                arguments,
                "DefenderFleet",
                result => result.DefenderFleet
            );
            Add<SpaceCombatResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<SpaceCombatResult, SpaceCombatResult.BattleOutcome>(
                arguments,
                "Winner",
                result => result.Winner
            );
            Add<BombardmentResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<BombardmentResult, Faction>(
                arguments,
                "AttackingFaction",
                result => result.AttackingFaction
            );
            Add<BombardmentResult, BombardmentType>(arguments, "Type", result => result.Type);
            Add<BombardmentResult, bool>(
                arguments,
                "PlanetDestroyed",
                result => result.PlanetDestroyed
            );
            Add<PlanetaryAssaultResult, Planet>(arguments, "Planet", result => result.Planet);
            Add<PlanetaryAssaultResult, Faction>(
                arguments,
                "AttackingFaction",
                result => result.AttackingFaction
            );
            Add<PlanetaryAssaultResult, bool>(arguments, "Success", result => result.Success);
            Add<PlanetaryAssaultResult, bool>(
                arguments,
                "BlockedByShields",
                result => result.BlockedByShields
            );
            Add<DuelResult, Officer>(
                arguments,
                "FirstOfficer",
                result => result.EncounteredOfficer
            );
            Add<DuelResult, Officer>(arguments, "SecondOfficer", result => result.OpposingOfficer);
            Add<DuelResult, IMissionParticipant>(
                arguments,
                "EncounteredParticipant",
                result => result.EncounteredParticipant
            );
            Add<DuelResult, IMissionParticipant>(
                arguments,
                "OpposingParticipant",
                result => result.OpposingParticipant
            );
            Add<DuelResult, string>(
                arguments,
                "EncounteredParticipantInstanceID",
                result => result.EncounteredParticipant?.InstanceID
            );
            Add<DuelResult, string>(
                arguments,
                "OpposingParticipantInstanceID",
                result => result.OpposingParticipant?.InstanceID
            );
            Add<DuelResult, string>(
                arguments,
                "EncounteredParticipantOwnerInstanceID",
                result => result.EncounteredParticipant?.OwnerInstanceID
            );
            Add<DuelResult, string>(
                arguments,
                "OpposingParticipantOwnerInstanceID",
                result => result.OpposingParticipant?.OwnerInstanceID
            );
            Add<DuelResult, bool>(
                arguments,
                "EncounteredParticipantDefeated",
                result => result.EncounteredParticipantDefeated
            );
            Add<DuelResult, bool>(
                arguments,
                "OpposingParticipantDefeated",
                result => result.OpposingParticipantDefeated
            );
            Add<DuelResult, string>(
                arguments,
                "FirstOfficerInstanceID",
                result => result.EncounteredOfficer?.InstanceID
            );
            Add<DuelResult, string>(
                arguments,
                "SecondOfficerInstanceID",
                result => result.OpposingOfficer?.InstanceID
            );
            Add<DuelResult, string>(
                arguments,
                "FirstOfficerOwnerInstanceID",
                result => result.EncounteredOfficer?.OwnerInstanceID
            );
            Add<DuelResult, string>(
                arguments,
                "SecondOfficerOwnerInstanceID",
                result => result.OpposingOfficer?.OwnerInstanceID
            );
            Add<DuelResult, Planet>(arguments, "Location", result => result.Location);
            Add<DuelResult, bool>(
                arguments,
                "FirstOfficerCaptured",
                result => result.EncounteredOfficerCaptured
            );
            Add<DuelResult, int>(
                arguments,
                "FirstOfficerInjury",
                result => result.EncounteredOfficerInjury
            );
            Add<DuelResult, int>(
                arguments,
                "SecondOfficerInjury",
                result => result.OpposingOfficerInjury
            );
            Add<DuelResult, string>(arguments, "ImagePath", result => result.ImagePath);
            Add<DuelResult, string>(arguments, "AudioPath", result => result.AudioPath);
            Add<ManufacturingDeployedResult, Faction>(
                arguments,
                "Faction",
                result => result.Faction
            );
            Add<ManufacturingDeployedResult, IGameEntity>(
                arguments,
                "DeployedObject",
                result => result.DeployedObject
            );
            Add<ManufacturingDeployedResult, IGameEntity>(
                arguments,
                "Location",
                result => result.Location
            );
            return arguments;
        }

        /// <summary>
        /// Adds a strongly typed argument to the trigger contract.
        /// </summary>
        /// <typeparam name="TResult">The supported simulation-result type.</typeparam>
        /// <typeparam name="TValue">The exposed argument type.</typeparam>
        /// <param name="arguments">The trigger contract being built.</param>
        /// <param name="name">The authored argument name.</param>
        /// <param name="resolve">The function that resolves the argument value.</param>
        private static void Add<TResult, TValue>(
            IDictionary<(Type, string), GameTriggerArgument> arguments,
            string name,
            Func<TResult, TValue> resolve
        )
            where TResult : GameResult =>
            arguments.Add((typeof(TResult), name), GameTriggerArgument.Create(resolve));
    }
}
