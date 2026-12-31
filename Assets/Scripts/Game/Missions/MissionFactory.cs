using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Research;
using Rebellion.Game.Units;

namespace Rebellion.Game.Missions
{
    /// <summary>
    /// Identifies the kind of target accepted by a mission option.
    /// </summary>
    public enum MissionTargetKind
    {
        Planet,
        Manufacturable,
        Officer,
    }

    /// <summary>
    /// Represents a selectable mission option exposed to planning or UI code.
    /// </summary>
    public sealed class MissionOption
    {
        public string MissionTypeID { get; }
        public string DisplayName { get; }
        public SkillRating ParticipantRating { get; }
        public SkillRating DecoyParticipantRating { get; }
        public ResearchDiscipline? Discipline { get; }
        public MissionTargetKind TargetKind { get; }

        /// <summary>
        /// Whether the picker offers a repeat variant for this single-attempt mission.
        /// </summary>
        public bool CanRepeat { get; }

        /// <summary>
        /// Creates a selectable mission option.
        /// </summary>
        /// <param name="missionTypeID">The mission type ID used to start the mission.</param>
        /// <param name="displayName">The display name for this option.</param>
        /// <param name="participantRating">The rating primary participants use for the mission.</param>
        /// <param name="targetKind">The kind of target accepted by the mission.</param>
        /// <param name="decoyParticipantRating">The rating decoy participants use for the mission.</param>
        /// <param name="discipline">The research discipline used by research options.</param>
        /// <param name="canRepeat">Whether to offer a repeat variant in the picker.</param>
        public MissionOption(
            string missionTypeID,
            string displayName,
            SkillRating participantRating,
            MissionTargetKind targetKind,
            SkillRating decoyParticipantRating = SkillRating.None,
            ResearchDiscipline? discipline = null,
            bool canRepeat = false
        )
        {
            if (string.IsNullOrEmpty(missionTypeID))
                throw new ArgumentException("Mission type ID is required.", nameof(missionTypeID));

            MissionTypeID = missionTypeID;
            DisplayName = displayName ?? missionTypeID;
            ParticipantRating = participantRating;
            TargetKind = targetKind;
            DecoyParticipantRating = decoyParticipantRating;
            Discipline = discipline;
            CanRepeat = canRepeat;
        }
    }

    /// <summary>
    /// Thin router that delegates mission creation to each Mission subclass's TryCreate method.
    /// Handles shared validation (faction restrictions, participant eligibility) before routing.
    /// </summary>
    public class MissionFactory
    {
        private readonly GameRoot _game;
        private readonly HashSet<string> _participantIds = new(StringComparer.Ordinal);
        private static readonly List<MissionOption> _options = new List<MissionOption>
        {
            new MissionOption(
                ResearchMission.MissionTypeID,
                "Ship Design Research",
                SkillRating.ShipResearch,
                MissionTargetKind.Planet,
                discipline: ResearchDiscipline.ShipDesign
            ),
            new MissionOption(
                ResearchMission.MissionTypeID,
                "Troop Training Research",
                SkillRating.TroopResearch,
                MissionTargetKind.Planet,
                discipline: ResearchDiscipline.TroopTraining
            ),
            new MissionOption(
                ResearchMission.MissionTypeID,
                "Facility Design Research",
                SkillRating.FacilityResearch,
                MissionTargetKind.Planet,
                discipline: ResearchDiscipline.FacilityDesign
            ),
            new MissionOption(
                RecruitmentMission.MissionTypeID,
                "Recruitment",
                SkillRating.Leadership,
                MissionTargetKind.Planet
            ),
            new MissionOption(
                DiplomacyMission.MissionTypeID,
                "Diplomacy",
                SkillRating.Diplomacy,
                MissionTargetKind.Planet
            ),
            new MissionOption(
                RescueMission.MissionTypeID,
                "Rescue",
                SkillRating.Combat,
                MissionTargetKind.Officer,
                SkillRating.Espionage
            ),
            new MissionOption(
                SabotageMission.MissionTypeID,
                "Sabotage",
                SkillRating.Combat,
                MissionTargetKind.Manufacturable,
                SkillRating.Espionage
            ),
            new MissionOption(
                SabotageMission.DeathStarMissionTypeID,
                SabotageMission.DeathStarDisplayName,
                SkillRating.Combat,
                MissionTargetKind.Manufacturable,
                SkillRating.Espionage
            ),
            new MissionOption(
                AbductionMission.MissionTypeID,
                "Abduction",
                SkillRating.Combat,
                MissionTargetKind.Officer,
                SkillRating.Espionage
            ),
            new MissionOption(
                SubdueUprisingMission.MissionTypeID,
                "Subdue Uprising",
                SkillRating.Leadership,
                MissionTargetKind.Planet
            ),
            new MissionOption(
                AssassinationMission.MissionTypeID,
                "Assassination",
                SkillRating.Combat,
                MissionTargetKind.Officer,
                SkillRating.Espionage
            ),
            new MissionOption(
                InciteUprisingMission.MissionTypeID,
                "Incite Uprising",
                SkillRating.Leadership,
                MissionTargetKind.Planet,
                SkillRating.Espionage
            ),
            new MissionOption(
                ReconnaissanceMission.MissionTypeID,
                "Reconnaissance",
                SkillRating.Espionage,
                MissionTargetKind.Planet,
                SkillRating.Espionage
            ),
            new MissionOption(
                JediTrainingMission.MissionTypeID,
                "Jedi Training",
                SkillRating.Diplomacy,
                MissionTargetKind.Planet
            ),
            new MissionOption(
                EspionageMission.MissionTypeID,
                "Espionage",
                SkillRating.Espionage,
                MissionTargetKind.Planet,
                SkillRating.Espionage,
                canRepeat: true
            ),
        };

        private static readonly Dictionary<
            (string MissionType, ResearchDiscipline? Discipline),
            MissionOption
        > _optionsByType = _options.ToDictionary(option =>
            (option.MissionTypeID, option.Discipline)
        );

        /// <summary>
        /// Initializes a mission factory for the supplied game state.
        /// </summary>
        /// <param name="game">The game state used for validation and mission configuration.</param>
        public MissionFactory(GameRoot game)
        {
            _game = game;
        }

        /// <summary>
        /// Returns the mission options that can create a mission from the supplied context.
        /// </summary>
        /// <param name="context">The resolved mission context containing the target and participants to evaluate.</param>
        /// <returns>The mission options that pass mission creation validation.</returns>
        public List<MissionOption> GetAvailableMissionOptions(MissionContext context)
        {
            List<MissionOption> options = new List<MissionOption>();
            if (context == null)
                return options;

            foreach (MissionOption option in _options)
            {
                if (!AcceptsTarget(context, option.TargetKind))
                    continue;

                MissionContext optionContext = CreateOptionContext(context, option);
                if (TryCreateMission(optionContext, out _))
                    options.Add(option);
            }

            return options;
        }

        /// <summary>
        /// Creates a mission when the supplied context is valid.
        /// </summary>
        /// <param name="context">The resolved mission context to evaluate.</param>
        /// <param name="mission">The created mission when creation succeeds.</param>
        /// <returns>True when a mission was created.</returns>
        public bool TryCreateMission(MissionContext context, out Mission mission)
        {
            mission = null;
            if (_game == null || context == null || string.IsNullOrEmpty(context.MissionTypeID))
                return false;

            Planet location =
                context.Location as Planet ?? context.Location?.GetParentOfType<Planet>();
            if (
                location?.IsDestroyed == true
                || _game.GetSceneNodeByInstanceID<Planet>(location?.InstanceID)?.IsDestroyed == true
            )
                return false;

            _optionsByType.TryGetValue(
                (context.MissionTypeID, context.Discipline),
                out MissionOption option
            );
            if (
                option == null
                || !AcceptsTarget(context, option.TargetKind)
                || (context.IsRepeating && !option.CanRepeat)
            )
                return false;

            MissionContext resolvedContext = new MissionContext
            {
                Game = _game,
                MissionTypeID = context.MissionTypeID,
                OwnerInstanceId = context.OwnerInstanceId,
                Location = context.Location,
                SelectedTarget = context.SelectedTarget,
                MainParticipants = context.MainParticipants ?? new List<IMissionParticipant>(),
                DecoyParticipants = context.DecoyParticipants ?? new List<IMissionParticipant>(),
                Discipline = context.Discipline,
                IsRepeating = context.IsRepeating,
            };

            if (resolvedContext.MainParticipants.Count == 0)
                return false;

            if (!HasUniqueParticipants(resolvedContext))
                return false;

            if (!HasSharedOrigin(resolvedContext))
                return false;

            Faction faction = _game
                .GetFactions()
                .Find(f => f.InstanceID == resolvedContext.OwnerInstanceId);
            if (faction == null)
                return false;

            if (faction.DisallowedMissionTypeIDs.Contains(resolvedContext.MissionTypeID))
                return false;

            foreach (
                IMissionParticipant missionParticipant in resolvedContext.MainParticipants.Concat(
                    resolvedContext.DecoyParticipants
                )
            )
            {
                if (
                    missionParticipant?.GetOwnerInstanceID() != resolvedContext.OwnerInstanceId
                    || !missionParticipant.IsActive()
                    || missionParticipant is Officer { InjuryPoints: > 0 }
                    || missionParticipant.IsOnMission()
                    || !missionParticipant.IsMovable()
                    || missionParticipant.GetTransitMovement() != null
                    || missionParticipant.CanPerformMission(resolvedContext.MissionTypeID) != true
                )
                    return false;
            }

            mission = TryCreateByType(resolvedContext);
            return mission != null;
        }

        /// <summary>
        /// Ensures an assignment does not contain the same participant more than once or use one
        /// participant as both a primary agent and a decoy.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <returns>True when the unique participants condition is met; otherwise false.</returns>
        private bool HasUniqueParticipants(MissionContext context)
        {
            if (context.MainParticipants.Count == 1 && context.DecoyParticipants.Count == 0)
                return !string.IsNullOrEmpty(context.MainParticipants[0]?.InstanceID);

            _participantIds.Clear();
            foreach (IMissionParticipant participant in context.MainParticipants)
                if (
                    participant == null
                    || string.IsNullOrEmpty(participant.InstanceID)
                    || !_participantIds.Add(participant.InstanceID)
                )
                    return false;
            foreach (IMissionParticipant participant in context.DecoyParticipants)
                if (
                    participant == null
                    || string.IsNullOrEmpty(participant.InstanceID)
                    || !_participantIds.Add(participant.InstanceID)
                )
                    return false;
            return true;
        }

        /// <summary>
        /// Ensures every primary and decoy participant departs from the same planetary context.
        /// </summary>
        /// <param name="context">The mission context containing the complete participant roster.</param>
        /// <returns>True when every participant resolves to the same planet.</returns>
        private static bool HasSharedOrigin(MissionContext context)
        {
            string originInstanceID = null;
            foreach (
                IMissionParticipant participant in context.MainParticipants.Concat(
                    context.DecoyParticipants
                )
            )
            {
                string participantOriginInstanceID = participant
                    ?.GetParentOfType<Planet>()
                    ?.InstanceID;
                if (string.IsNullOrEmpty(participantOriginInstanceID))
                    return false;

                if (originInstanceID == null)
                    originInstanceID = participantOriginInstanceID;
                else if (
                    !string.Equals(
                        originInstanceID,
                        participantOriginInstanceID,
                        StringComparison.Ordinal
                    )
                )
                    return false;
            }

            return originInstanceID != null;
        }

        /// <summary>
        /// Determines whether a mission context supplies the target required by an option.
        /// </summary>
        /// <param name="context">The mission context containing the selected target.</param>
        /// <param name="targetKind">The target kind required by the mission option.</param>
        /// <returns>True when the selected target satisfies the option contract.</returns>
        private static bool AcceptsTarget(MissionContext context, MissionTargetKind targetKind)
        {
            return targetKind switch
            {
                MissionTargetKind.Planet => context.Location != null
                    && (
                        context.SelectedTarget == null || context.SelectedTarget == context.Location
                    ),
                MissionTargetKind.Manufacturable => context.SelectedTarget is IManufacturable,
                MissionTargetKind.Officer => context.SelectedTarget is Officer,
                _ => false,
            };
        }

        /// <summary>
        /// Creates a mission context for a specific mission option.
        /// </summary>
        /// <param name="context">The source context containing target and participant details.</param>
        /// <param name="option">The mission option being evaluated.</param>
        /// <returns>The context populated with the option's mission type and discipline.</returns>
        private static MissionContext CreateOptionContext(
            MissionContext context,
            MissionOption option
        )
        {
            return new MissionContext
            {
                Game = context.Game,
                MissionTypeID = option.MissionTypeID,
                OwnerInstanceId = context.OwnerInstanceId,
                Location = context.Location,
                SelectedTarget = context.SelectedTarget,
                MainParticipants = context.MainParticipants,
                DecoyParticipants = context.DecoyParticipants,
                Discipline = option.Discipline,
            };
        }

        /// <summary>
        /// Dispatches to the appropriate mission subclass's TryCreate based on mission context.
        /// </summary>
        /// <param name="ctx">Context containing participants, target, and owner info.</param>
        /// <returns>The created mission, or null if creation fails.</returns>
        private static Mission TryCreateByType(MissionContext ctx)
        {
            return ctx.MissionTypeID switch
            {
                ReconnaissanceMission.MissionTypeID => ReconnaissanceMission.TryCreate(ctx),
                DiplomacyMission.MissionTypeID => DiplomacyMission.TryCreate(ctx),
                RecruitmentMission.MissionTypeID => RecruitmentMission.TryCreate(ctx),
                SubdueUprisingMission.MissionTypeID => SubdueUprisingMission.TryCreate(ctx),
                AbductionMission.MissionTypeID => AbductionMission.TryCreate(ctx),
                AssassinationMission.MissionTypeID => AssassinationMission.TryCreate(ctx),
                EspionageMission.MissionTypeID => EspionageMission.TryCreate(ctx),
                SabotageMission.MissionTypeID or SabotageMission.DeathStarMissionTypeID =>
                    SabotageMission.TryCreate(ctx),
                InciteUprisingMission.MissionTypeID => InciteUprisingMission.TryCreate(ctx),
                RescueMission.MissionTypeID => RescueMission.TryCreate(ctx),
                ResearchMission.MissionTypeID => ctx.Discipline.HasValue
                    ? ResearchMission.TryCreate(ctx, ctx.Discipline.Value)
                    : null,
                JediTrainingMission.MissionTypeID => JediTrainingMission.TryCreate(ctx),
                _ => null,
            };
        }
    }
}
