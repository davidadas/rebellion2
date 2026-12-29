using System.Collections.Generic;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Scripting
{
    /// <summary>
    /// Defines a typed predicate over one concrete kind of simulation result.
    /// </summary>
    [PersistableObject]
    public abstract class GameTrigger
    {
        // Trigger Bindings.
        public List<GameBinding> Bindings { get; set; } = new List<GameBinding>();
    }

    #region Planet

    /// <summary>
    /// Activates when ownership of a planet changes.
    /// </summary>
    [PersistableObject(Name = "PlanetOwnershipChanged")]
    public sealed class PlanetOwnershipChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string PreviousOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string NewOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public PlanetOwnershipChangeReason? Reason { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a recorded planet statistic changes.
    /// </summary>
    [PersistableObject(Name = "PlanetStatChanged")]
    public sealed class PlanetStatChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public PlanetChangeCategory? Category { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a planet's blockade state changes.
    /// </summary>
    [PersistableObject(Name = "BlockadeChanged")]
    public sealed class BlockadeChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public bool? IsBlockaded { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an uprising begins on a planet.
    /// </summary>
    [PersistableObject(Name = "UprisingStarted")]
    public sealed class UprisingStartedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string InstigatorFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an uprising ends on a planet.
    /// </summary>
    [PersistableObject(Name = "UprisingEnded")]
    public sealed class UprisingEndedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when intelligence is revealed to a faction.
    /// </summary>
    [PersistableObject(Name = "IntelligenceRevealed")]
    public sealed class IntelligenceRevealedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string RecipientFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string ObservationInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a faction cannot meet a maintenance obligation.
    /// </summary>
    [PersistableObject(Name = "MaintenanceRequired")]
    public sealed class MaintenanceRequiredTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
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
    public sealed class HeadquartersLostTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string DefenderFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string AttackerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public HeadquartersLossOutcome? Outcome { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a faction advances one research discipline.
    /// </summary>
    [PersistableObject(Name = "ResearchAdvanced")]
    public sealed class ResearchAdvancedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public ResearchDiscipline? Discipline { get; set; }

        [PersistableAttribute]
        public string TechnologyTypeID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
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
    public sealed class MissionCompletedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string MissionTypeID { get; set; }

        [PersistableAttribute]
        public MissionOutcome? Outcome { get; set; }

        [PersistableAttribute]
        public MissionCompletionReason? CompletionReason { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }

        public MissionParticipantFilter Participants { get; set; }
    }

    /// <summary>
    /// Activates when a newly created mission satisfies the authored mission filters.
    /// </summary>
    [PersistableObject(Name = "MissionStarted")]
    public sealed class MissionStartedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string MissionTypeID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }

        public MissionParticipantFilter Participants { get; set; }
    }

    #endregion

    #region Officer

    /// <summary>
    /// Activates when an officer's capture state changes.
    /// </summary>
    [PersistableObject(Name = "OfficerCaptureChanged")]
    public sealed class OfficerCaptureChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public bool? IsCaptured { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer is killed.
    /// </summary>
    [PersistableObject(Name = "OfficerKilled")]
    public sealed class OfficerKilledTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer is injured.
    /// </summary>
    [PersistableObject(Name = "OfficerInjured")]
    public sealed class OfficerInjuredTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer recruitment result is produced.
    /// </summary>
    [PersistableObject(Name = "OfficerRecruited")]
    public sealed class OfficerRecruitedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer's Force discovery state changes.
    /// </summary>
    [PersistableObject(Name = "ForceDiscoveryChanged")]
    public sealed class ForceDiscoveryChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string DiscovererInstanceID { get; set; }

        [PersistableAttribute]
        public ForceEventType? EventType { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when an officer takes, changes or leaves a command post.
    /// </summary>
    [PersistableObject(Name = "OfficerRankChanged")]
    public sealed class OfficerRankChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public OfficerRank? PreviousRank { get; set; }

        [PersistableAttribute]
        public OfficerRank? Rank { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when progression changes the configured Force rank label.
    /// </summary>
    [PersistableObject(Name = "ForceRankChanged")]
    public sealed class ForceRankChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string OfficerInstanceID { get; set; }

        [PersistableAttribute]
        public ForceRankLabel? PreviousRank { get; set; }

        [PersistableAttribute]
        public ForceRankLabel? Rank { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    #endregion

    #region Unit Lifecycle

    /// <summary>
    /// Activates when ownership of a unit changes.
    /// </summary>
    [PersistableObject(Name = "UnitOwnershipChanged")]
    public sealed class UnitOwnershipChangedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string PreviousOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string NewOwnerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a game unit is created.
    /// </summary>
    [PersistableObject(Name = "UnitCreated")]
    public sealed class UnitCreatedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a game unit is destroyed.
    /// </summary>
    [PersistableObject(Name = "UnitDestroyed")]
    public sealed class UnitDestroyedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public UnitDestructionReason? Reason { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a unit-arrival result satisfies the authored identity filters.
    /// </summary>
    [PersistableObject(Name = "UnitArrived")]
    public sealed class UnitArrivedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string DestinationInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    #endregion

    #region Combat

    /// <summary>
    /// Activates when a space battle is resolved.
    /// </summary>
    [PersistableObject(Name = "SpaceCombatCompleted")]
    public sealed class SpaceCombatCompletedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string PlanetInstanceID { get; set; }

        [PersistableAttribute]
        public string AttackerFactionInstanceID { get; set; }

        [PersistableAttribute]
        public string DefenderFactionInstanceID { get; set; }

        [PersistableAttribute]
        public SpaceCombatResult.BattleOutcome? Winner { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when orbital bombardment is resolved.
    /// </summary>
    [PersistableObject(Name = "BombardmentCompleted")]
    public sealed class BombardmentCompletedTrigger : GameTrigger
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

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a planetary assault is resolved.
    /// </summary>
    [PersistableObject(Name = "PlanetaryAssaultCompleted")]
    public sealed class PlanetaryAssaultCompletedTrigger : GameTrigger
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

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    /// <summary>
    /// Activates when a completed duel satisfies the authored officer and source filters.
    /// </summary>
    [PersistableObject(Name = "DuelCompleted")]
    public sealed class DuelCompletedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string FirstOfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string SecondOfficerInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    #endregion

    #region Manufacturing

    /// <summary>
    /// Activates when a manufactured unit is deployed.
    /// </summary>
    [PersistableObject(Name = "ManufacturingCompleted")]
    public sealed class ManufacturingCompletedTrigger : GameTrigger
    {
        [PersistableAttribute]
        public string FactionInstanceID { get; set; }

        [PersistableAttribute]
        public string UnitInstanceID { get; set; }

        [PersistableAttribute]
        public string LocationInstanceID { get; set; }

        [PersistableAttribute]
        public string SourceEventInstanceID { get; set; }
    }

    #endregion
}
