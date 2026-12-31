using System;
using System.Collections.Generic;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Scripting
{
    /// <summary>
    /// Defines the filters and bindings that activate an event for a simulation result.
    /// </summary>
    [PersistableObject]
    public abstract class GameTrigger
    {
        [PersistableIgnore]
        internal abstract Type ResultType { get; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }

        public List<GameBinding> Bindings { get; set; } = new List<GameBinding>();
    }

    /// <summary>
    /// Associates an authored trigger with the result type used for dispatch and bindings.
    /// </summary>
    /// <typeparam name="TResult">The simulation result to match, including derived results.</typeparam>
    public abstract class GameTrigger<TResult> : GameTrigger
        where TResult : GameResult
    {
        [PersistableIgnore]
        internal sealed override Type ResultType => typeof(TResult);
    }

    #region Planet

    /// <summary>
    /// Activates when ownership of a planet changes.
    /// </summary>
    [PersistableObject(Name = "PlanetOwnershipChanged")]
    public sealed class PlanetOwnershipChangedTrigger : GameTrigger<PlanetOwnershipChangedResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string PreviousOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string NewOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public PlanetOwnershipChangeReason? Reason { get; set; }
    }

    /// <summary>
    /// Activates when a recorded planet statistic changes.
    /// </summary>
    [PersistableObject(Name = "PlanetStatChanged")]
    public sealed class PlanetStatChangedTrigger : GameTrigger<PlanetStatChangedResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public PlanetChangeCategory? Category { get; set; }
    }

    /// <summary>
    /// Activates when a planet's blockade state changes.
    /// </summary>
    [PersistableObject(Name = "BlockadeChanged")]
    public sealed class BlockadeChangedTrigger : GameTrigger<BlockadeChangedResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public bool? IsBlockaded { get; set; }
    }

    /// <summary>
    /// Activates when an uprising begins on a planet.
    /// </summary>
    [PersistableObject(Name = "PlanetUprisingStarted")]
    [PersistableReadAlias("UprisingStarted", Deprecated = true)]
    public sealed class UprisingStartedTrigger : GameTrigger<PlanetUprisingStartedResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string InstigatorFactionInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an uprising ends on a planet.
    /// </summary>
    [PersistableObject(Name = "PlanetUprisingEnded")]
    [PersistableReadAlias("UprisingEnded", Deprecated = true)]
    public sealed class UprisingEndedTrigger : GameTrigger<PlanetUprisingEndedResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when intelligence is revealed to a faction.
    /// </summary>
    [PersistableObject(Name = "IntelligenceRevealed")]
    public sealed class IntelligenceRevealedTrigger : GameTrigger<IntelligenceRevealedResult>
    {
        [PersistableAttribute]
        public string RecipientFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string ObservationInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a faction cannot meet a maintenance obligation.
    /// </summary>
    [PersistableObject(Name = "MaintenanceRequired")]
    public sealed class MaintenanceRequiredTrigger : GameTrigger<MaintenanceRequiredResult>
    {
        [PersistableAttribute]
        public string FactionInstanceID { get; set; }
    }

    #endregion

    #region Faction

    /// <summary>
    /// Identifies how a faction lost its headquarters.
    /// </summary>
    public enum HeadquartersLossOutcome
    {
        Captured,
        Neutralized,
        Destroyed,
    }

    /// <summary>
    /// Activates when a faction's headquarters is captured, neutralized, or destroyed.
    /// </summary>
    [PersistableObject(Name = "HeadquartersLost")]
    public sealed class HeadquartersLostTrigger : GameTrigger<HeadquartersLostResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string DefenderFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string AttackerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public HeadquartersLossOutcome? Outcome { get; set; }
    }

    /// <summary>
    /// Activates when a faction advances one research discipline.
    /// </summary>
    [PersistableObject(Name = "ResearchAdvanced")]
    public sealed class ResearchAdvancedTrigger : GameTrigger<ResearchOrderedResult>
    {
        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public ResearchDiscipline? Discipline { get; set; }

        [PersistableAttribute]
        public string TechnologyTypeID { get; set; }
    }

    #endregion

    #region Mission

    /// <summary>
    /// Selects the participants that qualify a mission result.
    /// </summary>
    [PersistableObject(Name = "Participants")]
    public sealed class MissionParticipantFilter
    {
        [PersistableInlineCollection]
        public List<GameSelector> Selectors { get; set; } = new List<GameSelector>();
    }

    /// <summary>
    /// Activates when a completed mission satisfies the authored mission filters.
    /// </summary>
    [PersistableObject(Name = "MissionCompleted")]
    public sealed class MissionCompletedTrigger : GameTrigger<MissionCompletedResult>
    {
        [PersistableAttribute]
        public string MissionTypeID { get; set; }

        [PersistableAttribute]
        public MissionOutcome? Outcome { get; set; }

        [PersistableAttribute]
        public MissionCompletionReason? CompletionReason { get; set; }

        public MissionParticipantFilter Participants { get; set; }
    }

    /// <summary>
    /// Activates when a newly created mission satisfies the authored mission filters.
    /// </summary>
    [PersistableObject(Name = "MissionStarted")]
    public sealed class MissionStartedTrigger : GameTrigger<MissionStartedResult>
    {
        [PersistableAttribute]
        public string MissionTypeID { get; set; }

        public MissionParticipantFilter Participants { get; set; }
    }

    #endregion

    #region Officer

    /// <summary>
    /// Activates when an officer takes command or is relieved.
    /// </summary>
    [PersistableObject(Name = "OfficerCommandChanged")]
    public sealed class OfficerCommandChangedTrigger : GameTrigger<OfficerCommandChangedResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer's capture state changes.
    /// </summary>
    [PersistableObject(Name = "OfficerCaptureChanged")]
    public sealed class OfficerCaptureChangedTrigger : GameTrigger<OfficerCaptureStateResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public bool? IsCaptured { get; set; }
    }

    /// <summary>
    /// Activates when an officer is killed.
    /// </summary>
    [PersistableObject(Name = "OfficerKilled")]
    public sealed class OfficerKilledTrigger : GameTrigger<OfficerKilledResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer is injured or fully recovers.
    /// </summary>
    [PersistableObject(Name = "OfficerInjuryChanged")]
    [PersistableReadAlias("OfficerInjured", Deprecated = true)]
    public sealed class OfficerInjuredTrigger : GameTrigger<OfficerInjuredResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer recruitment result is produced.
    /// </summary>
    [PersistableObject(Name = "OfficerRecruited")]
    public sealed class OfficerRecruitedTrigger : GameTrigger<OfficerRecruitedResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer's Force discovery state changes.
    /// </summary>
    [PersistableObject(Name = "ForceDiscoveryChanged")]
    public sealed class ForceDiscoveryChangedTrigger : GameTrigger<ForceDiscoveryResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string DiscovererInstanceID { get; set; }

        [PersistableAttribute]
        public ForceEventType? EventType { get; set; }
    }

    /// <summary>
    /// Activates when an officer's military rank changes.
    /// </summary>
    [PersistableObject(Name = "OfficerRankChanged")]
    public sealed class OfficerRankChangedTrigger : GameTrigger<OfficerRankChangedResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public OfficerRank? PreviousRank { get; set; }

        [PersistableAttribute]
        public OfficerRank? Rank { get; set; }
    }

    /// <summary>
    /// Activates when progression changes the configured Force rank label.
    /// </summary>
    [PersistableObject(Name = "ForceRankChanged")]
    public sealed class ForceRankChangedTrigger : GameTrigger<ForceProgressionResult>
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public ForceRankLabel? PreviousRank { get; set; }

        [PersistableAttribute]
        public ForceRankLabel? Rank { get; set; }
    }

    #endregion

    #region Unit Lifecycle

    /// <summary>
    /// Activates when ownership of a unit changes.
    /// </summary>
    [PersistableObject(Name = "UnitOwnershipChanged")]
    public sealed class UnitOwnershipChangedTrigger : GameTrigger<UnitOwnershipChangedResult>
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string PreviousOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string NewOwnerFactionInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a unit enters a production queue.
    /// </summary>
    [PersistableObject(Name = "UnitQueuedForProduction")]
    [PersistableReadAlias("UnitCreated", Deprecated = true)]
    public sealed class UnitCreatedTrigger : GameTrigger<GameObjectCreatedResult>
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a game unit is destroyed.
    /// </summary>
    [PersistableObject(Name = "UnitDestroyed")]
    public sealed class UnitDestroyedTrigger : GameTrigger<GameObjectDestroyedResult>
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public UnitDestructionReason? Reason { get; set; }
    }

    /// <summary>
    /// Activates when a unit-arrival result satisfies the authored identity filters.
    /// </summary>
    [PersistableObject(Name = "UnitArrived")]
    public sealed class UnitArrivedTrigger : GameTrigger<UnitArrivedResult>
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string DestinationInstanceID { get; set; }
    }

    #endregion

    #region Combat

    /// <summary>
    /// Activates when a space battle is resolved.
    /// </summary>
    [PersistableObject(Name = "SpaceCombatCompleted")]
    public sealed class SpaceCombatCompletedTrigger : GameTrigger<SpaceCombatResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string AttackerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string DefenderFactionInstanceID { get; set; }

        [PersistableAttribute]
        public SpaceCombatResult.BattleOutcome? Winner { get; set; }
    }

    /// <summary>
    /// Activates when orbital bombardment is resolved.
    /// </summary>
    [PersistableObject(Name = "BombardmentCompleted")]
    public sealed class BombardmentCompletedTrigger : GameTrigger<BombardmentResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string AttackerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string DefenderFactionInstanceID { get; set; }

        [PersistableAttribute]
        public BombardmentType? Type { get; set; }

        [PersistableAttribute]
        public bool? PlanetDestroyed { get; set; }
    }

    /// <summary>
    /// Activates when a planetary assault is resolved.
    /// </summary>
    [PersistableObject(Name = "PlanetaryAssaultCompleted")]
    public sealed class PlanetaryAssaultCompletedTrigger : GameTrigger<PlanetaryAssaultResult>
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string AttackerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string DefenderFactionInstanceID { get; set; }

        [PersistableAttribute]
        public bool? Success { get; set; }

        [PersistableAttribute]
        public bool? BlockedByShields { get; set; }
    }

    /// <summary>
    /// Activates when a completed duel satisfies the authored officer and source filters.
    /// </summary>
    [PersistableObject(Name = "DuelCompleted")]
    public sealed class DuelCompletedTrigger : GameTrigger<DuelResult>
    {
        [PersistableAttribute]
        public string FirstOfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string SecondOfficerInstanceID { get; set; }
    }

    #endregion

    #region Manufacturing

    /// <summary>
    /// Activates when a planet's production queue becomes empty.
    /// </summary>
    [PersistableObject(Name = "ManufacturingQueueEmptied")]
    [PersistableReadAlias("ManufacturingIdle", Deprecated = true)]
    public sealed class ManufacturingQueueEmptiedTrigger : GameTrigger<ManufacturingIdleResult>
    {
        [PersistableAttribute]
        public string ProductionPlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public ManufacturingType? ManufacturingType { get; set; }
    }

    /// <summary>
    /// Activates when a manufacturing order is placed.
    /// </summary>
    [PersistableObject(Name = "ManufacturingOrderPlaced")]
    [PersistableReadAlias("ManufacturingCompleted", Deprecated = true)]
    public sealed class ManufacturingCompletedTrigger : GameTrigger<ManufacturingDeployedResult>
    {
        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string LocationInstanceID { get; set; }
    }

    #endregion
}
