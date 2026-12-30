using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Results
{
    #region Enums

    public enum MissionOutcome
    {
        Success,
        Failed,
        Foiled,
    }

    public enum MissionCompletionReason
    {
        None,
        Success,
        Failure,
        Foiled,
        TargetUnavailable,
        TargetChangedSides,
        NoResearchFacilities,
        ResearchProgress,
        ResearchBreakthrough,
        UprisingProgress,
    }

    public enum ForceEventType
    {
        DiscoveringForceUser,
        ForceUserDiscovered,
    }

    /// <summary>
    /// Identifies the gameplay path that destroyed a unit.
    /// </summary>
    public enum UnitDestructionReason
    {
        Direct,
        Arrival,
        Maintenance,
        Sabotage,
        Combat,
        Detection,
    }

    public enum PlanetOwnershipChangeReason
    {
        None,
        PopularSupport,
        GarrisonRemoved,
        Assault,
    }

    #endregion

    public enum CombatSide
    {
        Attacker,
        Defender,
    }

    #region Planet

    /// <summary>
    /// Requests a signed popular-support shift for one faction on a planet.
    /// </summary>
    public class PopularSupportShiftResult : GameResult
    {
        public Planet Planet { get; set; }
        public Faction Faction { get; set; }
        public int Shift { get; set; }
    }

    /// <summary>
    /// A numeric attribute of a planet changed for a faction (energy, loyalty, raw materials, etc.).
    /// </summary>
    public class PlanetStatChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }

        [ScriptArgument, ScriptFilter]
        public PlanetChangeCategory Category { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        internal int PreviousValue => OldValue;

        public int OldValue { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        internal int CurrentValue => NewValue;

        public int NewValue { get; set; }
    }

    /// <summary>
    /// A system began or ended diverting produced resources through smuggling.
    /// </summary>
    public class SmugglingChangedResult : GameResult
    {
        public Planet Planet { get; set; }
        public Faction Controller { get; set; }
        public Faction Beneficiary { get; set; }
        public int OldPercent { get; set; }
        public int NewPercent { get; set; }
        public bool EndedByOwnershipChange { get; set; }
    }

    /// <summary>
    /// A blockade at a system started or ended.
    /// </summary>
    public class BlockadeChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [ScriptArgument]
        public Fleet BlockadingFleet { get; set; }

        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal bool IsBlockaded => Blockaded;

        public bool Blockaded { get; set; }
    }

    /// <summary>
    /// An uprising began on a planet.
    /// </summary>
    [PersistableReadAlias("UprisingStarted", Deprecated = true)]
    public class PlanetUprisingStartedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [ScriptArgument, ScriptFilter]
        public Faction InstigatorFaction { get; set; }
    }

    /// <summary>
    /// A planet is approaching an uprising.
    /// </summary>
    public class PlanetNearUprisingResult : GameResult
    {
        public Planet Planet { get; set; }
    }

    /// <summary>
    /// An uprising ended on a planet.
    /// </summary>
    [PersistableReadAlias("UprisingEnded", Deprecated = true)]
    public class PlanetUprisingEndedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }
    }

    /// <summary>
    /// An uprising incident supplied a faction with information about its location.
    /// The recorded information precedes any losses or support changes from the incident.
    /// </summary>
    public class PlanetUprisingIncidentResult : GameResult
    {
        public Planet Planet { get; set; }
        public Faction Faction { get; set; }
        public Faction Recipient { get; set; }
        public PlanetIntelligenceCategory Intelligence { get; set; }
    }

    /// <summary>
    /// Ownership of a planet changed hands.
    /// </summary>
    public class PlanetOwnershipChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string PreviousOwnerFactionInstanceID => PreviousOwner?.InstanceID;

        [ScriptArgument]
        public Faction PreviousOwner { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string NewOwnerFactionInstanceID => NewOwner?.InstanceID;

        [ScriptArgument]
        public Faction NewOwner { get; set; }

        [ScriptArgument, ScriptFilter]
        public PlanetOwnershipChangeReason Reason { get; set; }
        public List<string> ObserverFactionInstanceIDs { get; set; } = new List<string>();
        public List<string> BlockadedFactionInstanceIDs { get; set; }

        /// <summary>
        /// Captures the building and its journey at transfer time, before later orders run.
        /// </summary>
        internal IReadOnlyList<(
            Building Headquarters,
            MovementState Journey
        )> HeadquartersAtChange { get; set; }
    }

    /// <summary>
    /// A faction lost its headquarters to an opposing faction.
    /// </summary>
    public abstract class HeadquartersLostResult : GameResult
    {
        [PersistableIgnore]
        [ScriptArgument]
        public Building Headquarters { get; set; }

        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal HeadquartersLossOutcome Outcome =>
            this switch
            {
                HeadquartersCapturedResult => HeadquartersLossOutcome.Captured,
                HeadquartersNeutralizedResult => HeadquartersLossOutcome.Neutralized,
                HeadquartersDestroyedResult => HeadquartersLossOutcome.Destroyed,

                _ => throw new InvalidOperationException(
                    $"Unsupported headquarters loss result '{GetType().Name}'."
                ),
            };

        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string DefenderFactionInstanceID => Defender?.InstanceID;

        [ScriptArgument]
        public Faction Defender { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string AttackerFactionInstanceID => Attacker?.InstanceID;

        [ScriptArgument]
        public Faction Attacker { get; set; }
    }

    /// <summary>
    /// A faction's headquarters was captured by an opposing faction.
    /// </summary>
    public sealed class HeadquartersCapturedResult : HeadquartersLostResult { }

    /// <summary>
    /// A faction's headquarters lost control without another faction taking ownership.
    /// </summary>
    public sealed class HeadquartersNeutralizedResult : HeadquartersLostResult { }

    /// <summary>
    /// A faction's headquarters was destroyed.
    /// </summary>
    public sealed class HeadquartersDestroyedResult : HeadquartersLostResult { }

    /// <summary>
    /// The active regiment garrison at a planet changed.
    /// </summary>
    public class PlanetGarrisonChangedResult : GameResult
    {
        public Planet Planet { get; set; }
    }

    #endregion

    #region Faction

    /// <summary>
    /// Current observations about selected game objects were supplied to a faction.
    /// </summary>
    public class IntelligenceRevealedResult : GameResult
    {
        [PersistableIgnore]
        [ScriptFilter]
        internal string RecipientFactionInstanceID => Recipient?.InstanceID;

        [ScriptArgument]
        public Faction Recipient { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal List<ISceneNode> Observation => Observations;

        [ScriptArgument]
        public List<ISceneNode> Observations { get; set; } = new List<ISceneNode>();
        public PlanetIntelligenceCategory Category { get; set; }
        public bool IncludeDescendants { get; set; } = true;
    }

    /// <summary>
    /// A faction requires maintenance at a system.
    /// </summary>
    public class MaintenanceRequiredResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }
        public Planet Planet { get; set; }

        [ScriptArgument]
        public int Amount { get; set; }
    }

    /// <summary>
    /// A side research order advanced for one discipline.
    /// </summary>
    [PersistableReadAlias("ResearchAdvanced", Deprecated = true)]
    public class ResearchOrderedResult : GameResult
    {
        [PersistableIgnore]
        [ScriptFilter]
        internal string TechnologyTypeID => Technology?.Manufacturable?.GetTypeID();

        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }

        [ScriptArgument, ScriptFilter]
        public ResearchDiscipline Discipline { get; set; }

        [ScriptArgument]
        public int ResearchOrder { get; set; }

        [ScriptArgument]
        public int Capacity { get; set; }

        [ScriptArgument]
        public Technology Technology { get; set; }
    }

    /// <summary>
    /// A side research discipline became exhausted and has no further advances available.
    /// </summary>
    public class ResearchExhaustedResult : GameResult
    {
        public Faction Faction { get; set; }
        public ResearchDiscipline Discipline { get; set; }
        public int PreviousState { get; set; }
        public int NewState { get; set; }
    }

    /// <summary>
    /// A side has no remaining officers available for recruitment.
    /// </summary>
    public class RecruitmentExhaustedResult : GameResult
    {
        public Faction Faction { get; set; }
        public Planet Planet { get; set; }
    }

    /// <summary>
    /// A faction has won the game.
    /// </summary>
    public class VictoryResult : GameResult
    {
        public Faction Winner { get; set; }
        public List<Faction> DefeatedFactions { get; set; } = new List<Faction>();
        public GameVictoryCondition? GameMode { get; set; }
        public string Description { get; set; }
    }

    #endregion

    #region Mission

    /// <summary>
    /// A mission was created and its participants were dispatched.
    /// </summary>
    public class MissionStartedResult : GameResult
    {
        [ScriptArgument]
        public Mission Mission { get; set; }

        [ScriptArgument, ScriptFilter]
        public string MissionTypeID { get; set; }

        [ScriptArgument]
        public Planet Location { get; set; }

        [ScriptArgument]
        public List<IMissionParticipant> Participants { get; set; } =
            new List<IMissionParticipant>();
    }

    /// <summary>
    /// A mission completed with a recorded outcome.
    /// </summary>
    public class MissionCompletedResult : GameResult
    {
        public string MissionInstanceID { get; set; }

        [ScriptArgument]
        public Mission Mission { get; set; }

        [ScriptArgument]
        public string MissionName { get; set; }

        [ScriptArgument, ScriptFilter]
        public string MissionTypeID { get; set; }

        [ScriptArgument]
        public string TargetName { get; set; }

        [ScriptArgument]
        public Planet Location { get; set; }

        [ScriptArgument]
        public ContainerNode ReturnDestination { get; set; }

        [ScriptArgument]
        public List<IMissionParticipant> Participants { get; set; } =
            new List<IMissionParticipant>();

        [ScriptArgument, ScriptFilter]
        public MissionOutcome Outcome { get; set; }

        [ScriptArgument, ScriptFilter]
        public MissionCompletionReason CompletionReason { get; set; }

        /// <summary>
        /// Gets or sets whether the attempt lowered popular support for the enemy faction still controlling the target.
        /// </summary>
        public bool ReducedEnemySupport { get; set; }

        public string FoilingFactionInstanceID { get; set; }

        [ScriptArgument]
        public bool CanContinue { get; set; }
    }

    /// <summary>
    /// Reports officers who left a mission after their destination was resolved.
    /// </summary>
    internal sealed class MissionOfficersReleasedResult : GameResult
    {
        public string MissionInstanceID { get; set; }
        public IReadOnlyList<Officer> Officers { get; set; }
    }

    /// <summary>
    /// An espionage mission revealed intelligence about planets beyond its primary target.
    /// </summary>
    public class PlanetsRevealedResult : GameResult
    {
        public string MissionInstanceID { get; set; }
        public List<Planet> AdditionalPlanets { get; set; } = new List<Planet>();
    }

    #endregion

    #region Officer

    /// <summary>
    /// A Force discovery state changed: either an officer began scanning for Force users,
    /// or a hidden Force user was discovered by a scanner.
    /// </summary>
    [PersistableReadAlias("ForceDiscoveryChanged", Deprecated = true)]
    public class ForceDiscoveryResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public ForceEventType EventType { get; set; }

        [ScriptArgument, ScriptFilter]
        public Officer Officer { get; set; }

        [ScriptArgument, ScriptFilter]
        public Officer Discoverer { get; set; }

        [ScriptArgument]
        public int ForceRank { get; set; }
    }

    /// <summary>
    /// A recruitment mission completed (successfully or not).
    /// </summary>
    public class OfficerRecruitedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Officer Officer { get; set; }

        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }

        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }
    }

    /// <summary>
    /// A character's capture state changed (captured or released).
    /// </summary>
    [PersistableReadAlias("OfficerCaptureChanged", Deprecated = true)]
    public class OfficerCaptureStateResult : GameResult
    {
        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal Officer Officer => TargetOfficer ?? CapturedOfficer;

        public string MissionInstanceID { get; set; }

        public Officer TargetOfficer { get; set; }
        public ISceneNode ParentAtCapture { get; set; }

        [ScriptArgument, ScriptFilter]
        public bool IsCaptured { get; set; }
        public string CaptorInstanceID { get; set; }
        public ISceneNode CapturingUnit { get; set; }

        /// <summary>
        /// Gets the ship that intercepted a returning officer. The defender can leave it
        /// during the encounter, before custody is established.
        /// </summary>
        [PersistableIgnore]
        internal CapitalShip InterceptingShip { get; set; }

        /// <summary>
        /// Gets or sets whether a co-located capturing officer can hold the captive in place.
        /// </summary>
        public bool AllowCustodyWithCapturingUnit { get; set; }

        public Officer CapturedOfficer { get; set; }

        [ScriptArgument]
        public Officer LinkedOfficer { get; set; }

        [ScriptArgument]
        public IGameEntity Context { get; set; }
        public int Detail { get; set; }
    }

    /// <summary>
    /// A character was killed.
    /// </summary>
    public class OfficerKilledResult : GameResult
    {
        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal Officer Officer => TargetOfficer;

        public Officer TargetOfficer { get; set; }
        public ISceneNode ParentAtDeath { get; set; }

        [ScriptArgument]
        public IGameEntity Assassin { get; set; }

        [ScriptArgument]
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// A character was killed by an assassination mission.
    /// </summary>
    public sealed class OfficerAssassinatedResult : OfficerKilledResult { }

    /// <summary>
    /// A captured officer was rescued.
    /// </summary>
    public class OfficerRescuedResult : GameResult
    {
        public Officer Officer { get; set; }
        public Faction RescuingFaction { get; set; }
        public Planet Location { get; set; }
    }

    /// <summary>
    /// A character was injured.
    /// </summary>
    public class OfficerInjuredResult : GameResult
    {
        public string MissionInstanceID { get; set; }

        [ScriptArgument, ScriptFilter]
        public Officer Officer { get; set; }
        public ISceneNode ParentAtInjury { get; set; }

        /// <summary>
        /// Gets the injury total immediately before an encounter hit, when recorded.
        /// The officer may have taken further damage by the time the batch is reported.
        /// </summary>
        [PersistableIgnore]
        internal int? PreviousInjuryPoints { get; set; }

        [ScriptArgument]
        public int Severity { get; set; }
        public int Detail { get; set; }
    }

    /// <summary>
    /// An officer's military rank changed.
    /// </summary>
    public class OfficerRankChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Officer Officer { get; set; }

        [ScriptArgument, ScriptFilter]
        public OfficerRank Rank { get; set; }

        [ScriptArgument, ScriptFilter]
        public OfficerRank PreviousRank { get; set; }
    }

    /// <summary>
    /// An officer took command or was relieved. Context identifies the affected post.
    /// </summary>
    public class OfficerCommandChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Officer Officer { get; set; }

        [ScriptArgument]
        public IGameEntity CommandTarget { get; set; }

        [ScriptArgument]
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// A traitor was discovered.
    /// </summary>
    public class TraitorDiscoveredResult : GameResult
    {
        public Officer Officer { get; set; }
        public IGameEntity DiscoveredBy { get; set; }
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// An authored event made an officer eligible to use the Force.
    /// </summary>
    internal sealed class OfficerForceEligibilityChangedResult : GameResult
    {
        public Officer Officer { get; set; }
    }

    /// <summary>
    /// Records the effective Force rank before and after one progression operation.
    /// </summary>
    public abstract class ForceRankChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Officer Officer { get; set; }

        [ScriptArgument]
        public int PreviousForceRank { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        internal int ForceRank => CurrentForceRank;

        public int CurrentForceRank { get; set; }

        /// <summary>
        /// Resolves the previous rank using the active campaign thresholds.
        /// </summary>
        /// <param name="config">The active campaign configuration.</param>
        /// <returns>The rank before the change.</returns>
        [ScriptFilter]
        internal ForceRankLabel PreviousRank(GameConfig config) =>
            config.Jedi.GetRankLabel(PreviousForceRank);

        /// <summary>
        /// Resolves the current rank using the active campaign thresholds.
        /// </summary>
        /// <param name="config">The active campaign configuration.</param>
        /// <returns>The rank after the change.</returns>
        [ScriptFilter]
        internal ForceRankLabel Rank(GameConfig config) =>
            config.Jedi.GetRankLabel(CurrentForceRank);
    }

    /// <summary>
    /// A character's Force training progress changed.
    /// </summary>
    public class ForceTrainingResult : ForceRankChangedResult
    {
        public int Progress { get; set; }
        public int Detail { get; set; }
    }

    /// <summary>
    /// A character gained Force experience.
    /// </summary>
    public class ForceExperienceResult : ForceRankChangedResult
    {
        public int ExperienceGained { get; set; }
        public int Detail { get; set; }
    }

    /// <summary>
    /// A message was created and delivered to a faction.
    /// </summary>
    public sealed class MessageDeliveredResult : GameResult
    {
        public Faction Recipient { get; set; }
        public Message Message { get; set; }
        public AdvisorNotificationType NotificationType { get; set; }
        public AdvisorSubjectNotification AdvisorSubjectNotification { get; set; }
        public string AdvisorSubjectTypeID { get; set; }
        public AdvisorNotification AdvisorNotification { get; set; }
    }

    #endregion

    #region Unit Lifecycle

    /// <summary>
    /// Ownership of one unit changed hands.
    /// </summary>
    public sealed class UnitOwnershipChangedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public ISceneNode Unit { get; set; }

        /// <summary>
        /// The unit's planet at transfer time, before later actions can detach the unit.
        /// </summary>
        internal Planet Location { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string PreviousOwnerFactionInstanceID => PreviousOwner?.InstanceID;

        [ScriptArgument]
        public Faction PreviousOwner { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string NewOwnerFactionInstanceID => NewOwner?.InstanceID;

        [ScriptArgument]
        public Faction NewOwner { get; set; }
    }

    /// <summary>
    /// An authored event enabled or disabled a unit or container.
    /// </summary>
    internal sealed class SceneNodeActivationChangedResult : GameResult
    {
        public ISceneNode Node { get; set; }
        public bool IsActive { get; set; }
    }

    /// <summary>
    /// A game object was created.
    /// </summary>
    [PersistableReadAlias("UnitCreated", Deprecated = true)]
    public class GameObjectCreatedResult : GameResult
    {
        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal IGameEntity Unit => GameObject;

        public IGameEntity GameObject { get; set; }
    }

    /// <summary>
    /// A movement command placed the unit at its destination without transit.
    /// </summary>
    internal sealed class UnitPlacedResult : GameResult
    {
        public IMovable Unit { get; set; }
        public Planet PreviousPlanet { get; set; }
    }

    /// <summary>
    /// A game object was deployed.
    /// </summary>
    public class GameObjectDeployedResult : GameResult
    {
        public IGameEntity GameObject { get; set; }
    }

    /// <summary>
    /// A game object began moving toward a destination.
    /// </summary>
    public class GameObjectEnrouteResult : GameResult
    {
        public IGameEntity GameObject { get; set; }
        internal Planet PreviousPlanet { get; set; }
    }

    /// <summary>
    /// A game object's en-route active state changed.
    /// </summary>
    public class GameObjectEnrouteActiveResult : GameResult
    {
        public IGameEntity GameObject { get; set; }
        public bool IsActive { get; set; }
    }

    /// <summary>
    /// A unit completed transit and arrived at a planet or an off-map location.
    /// </summary>
    public class UnitArrivedResult : GameResult
    {
        [PersistableIgnore]
        [ScriptFilter]
        internal string DestinationInstanceID =>
            OffMapDestination?.InstanceID ?? Destination?.InstanceID;

        [ScriptArgument, ScriptFilter]
        public IGameEntity Unit { get; set; }

        [ScriptArgument]
        public Planet Destination { get; set; }

        [ScriptArgument]
        public OffMapLocation OffMapDestination { get; set; }

        [ScriptArgument]
        public string MovementGroupID { get; set; }
        public Fleet ArrivedFleet { get; set; }
    }

    /// <summary>
    /// A fleet completed its assigned waypoint route.
    /// </summary>
    public class FleetWaypointsCompletedResult : GameResult
    {
        public Fleet Fleet { get; set; }
        public Planet Destination { get; set; }
    }

    /// <summary>
    /// A game object was damaged.
    /// </summary>
    public class GameObjectDamagedResult : GameResult
    {
        public IGameEntity GameObject { get; set; }
        public int DamageValue { get; set; }
    }

    /// <summary>
    /// A game object was destroyed.
    /// </summary>
    [PersistableReadAlias("UnitDestroyed", Deprecated = true)]
    public class GameObjectDestroyedResult : GameResult
    {
        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal IGameEntity Unit => DestroyedObject;

        public IGameEntity DestroyedObject { get; set; }

        [ScriptArgument]
        public IGameEntity DestroyedBy { get; set; }
        internal bool CountsAsMilitaryLoss { get; set; }

        [ScriptArgument]
        public IGameEntity Context { get; set; }

        /// <summary>
        /// The object's planet before removal when the reporting context describes a different location.
        /// </summary>
        internal Planet Location { get; set; }

        [ScriptArgument, ScriptFilter]
        public UnitDestructionReason Reason { get; set; }
    }

    /// <summary>
    /// A saved squadron was lost during load because it had no eligible recovery destination.
    /// </summary>
    internal sealed class StrandedStarfighterLostResult : GameObjectDestroyedResult
    {
        internal Starfighter Fighter => (Starfighter)DestroyedObject;
        internal Planet Planet => (Planet)Context;

        /// <summary>
        /// Records the squadron and the hostile planet it was stationed at.
        /// </summary>
        /// <param name="fighter">The stranded squadron.</param>
        /// <param name="planet">The planet the squadron could not leave.</param>
        /// <param name="tick">The tick at which the save was restored.</param>
        internal StrandedStarfighterLostResult(Starfighter fighter, Planet planet, int tick)
        {
            DestroyedObject = fighter;
            Context = planet;
            Tick = tick;
        }
    }

    /// <summary>
    /// A game object was intentionally scrapped.
    /// </summary>
    public class GameObjectScrappedResult : GameResult
    {
        public IGameEntity ScrappedObject { get; set; }
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// A game object was destroyed on arrival at its destination.
    /// </summary>
    public class GameObjectDestroyedOnArrivalResult : GameObjectDestroyedResult
    {
        public IGameEntity Ref { get; set; }

        /// <summary>
        /// Creates a destruction result attributed to arrival processing.
        /// </summary>
        public GameObjectDestroyedOnArrivalResult()
        {
            Reason = UnitDestructionReason.Arrival;
        }
    }

    /// <summary>
    /// A game object was automatically scrapped.
    /// </summary>
    public class GameObjectAutoscrappedResult : GameObjectDestroyedResult
    {
        public IGameEntity Ref { get; set; }

        /// <summary>
        /// Creates a destruction result attributed to maintenance processing.
        /// </summary>
        public GameObjectAutoscrappedResult()
        {
            Reason = UnitDestructionReason.Maintenance;
        }
    }

    /// <summary>
    /// A game object was sabotaged and destroyed.
    /// </summary>
    public class GameObjectSabotagedResult : GameObjectDestroyedResult
    {
        /// <summary>
        /// Creates a destruction result attributed to sabotage.
        /// </summary>
        public GameObjectSabotagedResult()
        {
            Reason = UnitDestructionReason.Sabotage;
        }
    }

    #endregion

    #region Combat

    /// <summary>
    /// Records the complete outcome of a duel between two mission participants.
    /// </summary>
    [PersistableReadAlias("DuelCompleted", Deprecated = true)]
    public class DuelResult : GameResult
    {
        [PersistableIgnore]
        [ScriptArgument]
        internal string SecondOfficerOwnerInstanceID => OpposingOfficer?.OwnerInstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string FirstOfficerOwnerInstanceID => EncounteredOfficer?.OwnerInstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string SecondOfficerInstanceID => OpposingOfficer?.InstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string FirstOfficerInstanceID => EncounteredOfficer?.InstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string OpposingParticipantOwnerInstanceID => OpposingParticipant?.OwnerInstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string EncounteredParticipantOwnerInstanceID =>
            EncounteredParticipant?.OwnerInstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string OpposingParticipantInstanceID => OpposingParticipant?.InstanceID;

        [PersistableIgnore]
        [ScriptArgument]
        internal string EncounteredParticipantInstanceID => EncounteredParticipant?.InstanceID;

        [ScriptArgument]
        public IMissionParticipant EncounteredParticipant { get; set; }

        [ScriptArgument]
        public IMissionParticipant OpposingParticipant { get; set; }

        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal Officer FirstOfficer => EncounteredOfficer;

        /// <summary>
        /// Gets or sets the encountered participant when it is an officer.
        /// </summary>
        public Officer EncounteredOfficer
        {
            get => EncounteredParticipant as Officer;
            set => EncounteredParticipant = value;
        }

        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        internal Officer SecondOfficer => OpposingOfficer;

        /// <summary>
        /// Gets or sets the opposing participant when it is an officer.
        /// </summary>
        public Officer OpposingOfficer
        {
            get => OpposingParticipant as Officer;
            set => OpposingParticipant = value;
        }

        [ScriptArgument]
        public Planet Location { get; set; }

        [ScriptArgument]
        public bool EncounteredParticipantDefeated { get; set; }

        [ScriptArgument]
        public bool OpposingParticipantDefeated { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        internal bool FirstOfficerCaptured => EncounteredOfficerCaptured;

        public bool EncounteredOfficerCaptured { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        internal int FirstOfficerInjury => EncounteredOfficerInjury;

        public int EncounteredOfficerInjury { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        internal int SecondOfficerInjury => OpposingOfficerInjury;

        public int OpposingOfficerInjury { get; set; }

        [ScriptArgument]
        public string ImagePath { get; set; }

        [ScriptArgument]
        public string AudioPath { get; set; }
    }

    /// <summary>
    /// Requests playback of one content-addressed video after an authored event resolves.
    /// </summary>
    public sealed class VideoPlaybackRequestedResult : GameResult
    {
        public string Path { get; set; }
    }

    /// <summary>
    /// A fighter squadron took casualties during combat.
    /// </summary>
    public class FighterDamageResult : GameResult
    {
        public Starfighter Fighter { get; set; }
        public Fleet Fleet { get; set; }
        public int OldSize { get; set; }
        public int NewSize { get; set; }
    }

    /// <summary>
    /// A capital ship's hull reached full strength.
    /// </summary>
    public class ShipHullDamageResult : GameResult
    {
        public CapitalShip Ship { get; set; }
        public Fleet Fleet { get; set; }
        public int OldHull { get; set; }
        public int NewHull { get; set; }
    }

    /// <summary>
    /// A capital ship finished repairing its hull and installed components.
    /// </summary>
    public sealed class CapitalShipRepairedResult : GameResult
    {
        public CapitalShip Ship { get; set; }
        public Fleet Fleet { get; set; }
    }

    /// <summary>
    /// Hull and component damage sustained by a capital ship during space combat.
    /// </summary>
    [PersistableObject]
    public class ShipDamageResult
    {
        [PersistableIgnore]
        public CapitalShip Ship { get; set; }

        [PersistableMember]
        internal string ShipInstanceID { get; set; }

        public int HullBefore { get; set; }
        public int HullAfter { get; set; }

        [PersistableCollectionItem(Name = "Component")]
        public ComponentDamageResult[] ComponentDamage { get; set; }
    }

    /// <summary>
    /// Records the remaining health of a component by its ship-local identity.
    /// </summary>
    [PersistableObject]
    public sealed class ComponentDamageResult
    {
        [PersistableAttribute]
        public string ComponentID { get; set; }

        public double CurrentHealth { get; set; }
    }

    /// <summary>
    /// Assigns a surviving fighter squadron to a carrier or to the combat planet after recovery.
    /// </summary>
    [PersistableObject]
    public sealed class FighterRecoveryResult
    {
        [PersistableIgnore]
        public Starfighter Fighter { get; set; }

        [PersistableIgnore]
        public CapitalShip Carrier { get; set; }

        [PersistableMember]
        internal string FighterInstanceID { get; set; }

        [PersistableMember]
        internal string CarrierInstanceID { get; set; }

        [PersistableMember]
        internal bool DepartedIndependently { get; set; }
    }

    /// <summary>
    /// Losses sustained by a fighter squadron during space combat.
    /// </summary>
    [PersistableObject]
    public class FighterLossResult
    {
        [PersistableIgnore]
        public Starfighter Fighter { get; set; }

        [PersistableMember]
        internal string FighterInstanceID { get; set; }

        public int SquadsBefore { get; set; }
        public int SquadsAfter { get; set; }
    }

    /// <summary>
    /// Detached presentation state for one unit present when combat began.
    /// </summary>
    public class CombatUnitSnapshot
    {
        public ISceneNode Unit { get; set; }
        public bool WasOperational { get; set; }
        public bool Damaged { get; set; }
        public bool Destroyed { get; set; }
        public bool Captured { get; set; }

        /// <summary>
        /// Restores an existing detached snapshot without copying its unit reference again.
        /// </summary>
        private CombatUnitSnapshot() { }

        /// <summary>
        /// Captures one unit without retaining its live scene-graph identity.
        /// </summary>
        /// <param name="unit">The unit to capture.</param>
        public CombatUnitSnapshot(ISceneNode unit)
            : this(unit, null) { }

        // A deployed participant already owns a detached copy of its campaign unit.
        /// <summary>
        /// Captures report fields and reuses the detached battle copy when available.
        /// </summary>
        /// <param name="unit">The battle participant being evaluated or updated.</param>
        /// <param name="battleCopy">The already detached copy of the participant, when available.</param>
        internal CombatUnitSnapshot(ISceneNode unit, ISceneNode battleCopy)
        {
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));

            Unit = battleCopy ?? unit.CreateCopy();
            Unit.ParentInstanceID = unit.ParentInstanceID;
            Unit.LastParentInstanceID = unit.LastParentInstanceID;
            WasOperational = unit is not IMovable movable || movable.IsAtAssignedContainer();
            Captured = unit is Officer { IsCaptured: true };
        }

        /// <summary>
        /// Captures the ships and passengers present in the supplied fleets.
        /// </summary>
        /// <param name="fleets">The fleets whose units will be captured.</param>
        /// <returns>The detached unit snapshots in scene-graph order.</returns>
        public static List<CombatUnitSnapshot> CaptureFleetUnits(IEnumerable<Fleet> fleets)
        {
            return (fleets ?? Enumerable.Empty<Fleet>())
                .Where(fleet => fleet != null && fleet.Movement == null)
                .SelectMany(fleet => fleet.GetOperationalCapitalShips())
                .SelectMany(ship => ship.GetEmbarkedUnits<IMovable>().Prepend(ship))
                .Distinct()
                .Select(unit => new CombatUnitSnapshot(unit))
                .ToList();
        }

        /// <summary>
        /// Captures one owner's planetary units, excluding units assigned to fleets.
        /// </summary>
        /// <param name="planet">The planet whose units will be captured.</param>
        /// <param name="ownerInstanceId">The owner whose units will be captured.</param>
        /// <returns>The detached unit snapshots in scene-graph order.</returns>
        public static List<CombatUnitSnapshot> CapturePlanetUnits(
            Planet planet,
            string ownerInstanceId
        )
        {
            return planet
                    ?.GetStationedUnits<IMovable>()
                    .Where(unit =>
                        unit is not Fleet && unit.GetOwnerInstanceID() == ownerInstanceId
                    )
                    .Distinct()
                    .Select(unit => new CombatUnitSnapshot(unit))
                    .ToList()
                ?? new List<CombatUnitSnapshot>();
        }

        /// <summary>
        /// Applies completed combat damage and destruction to captured unit state.
        /// </summary>
        /// <param name="units">The captured units to update.</param>
        /// <param name="damagedUnits">The units damaged during combat.</param>
        /// <param name="destroyedUnits">The units destroyed during combat.</param>
        public static void RecordOutcomes(
            IEnumerable<CombatUnitSnapshot> units,
            IEnumerable<ISceneNode> damagedUnits,
            IEnumerable<ISceneNode> destroyedUnits
        )
        {
            HashSet<string> damagedIds = GetInstanceIDs(damagedUnits);
            HashSet<string> destroyedIds = GetInstanceIDs(destroyedUnits);

            foreach (CombatUnitSnapshot unit in units ?? Enumerable.Empty<CombatUnitSnapshot>())
            {
                string instanceId = unit?.Unit?.GetInstanceID();
                if (string.IsNullOrEmpty(instanceId))
                    continue;

                unit.Damaged |= damagedIds.Contains(instanceId);
                unit.Destroyed |= destroyedIds.Contains(instanceId);
            }
        }

        /// <summary>
        /// Collects the stable identifiers of non-null scene nodes.
        /// </summary>
        /// <param name="units">The scene nodes whose identifiers will be collected.</param>
        /// <returns>The nonblank scene-node identifiers.</returns>
        private static HashSet<string> GetInstanceIDs(IEnumerable<ISceneNode> units)
        {
            return (units ?? Enumerable.Empty<ISceneNode>())
                .Where(unit => unit != null && !string.IsNullOrEmpty(unit.GetInstanceID()))
                .Select(unit => unit.GetInstanceID())
                .ToHashSet();
        }
    }

    /// <summary>
    /// Outcome of space combat between two fleets.
    /// </summary>
    [PersistableObject]
    [PersistableReadAlias("SpaceCombatCompleted", Deprecated = true)]
    public class SpaceCombatResult : GameResult
    {
        // Names and numeric values are part of saved reports and synchronized battle results.
        public enum BattleOutcome
        {
            Attacker,
            Defender,
            Draw,
        }

        public enum SideOutcome
        {
            Unknown,
            Active,
            Destroyed,
            Withdrawn,
        }

        /// <summary>
        /// Gets whether this encounter imported a manually played battle, including any continuation.
        /// </summary>
        internal bool IsTacticalCombat { get; set; }

        /// <summary>
        /// Gets the faction that explicitly requested withdrawal, or null for an automatic resolution.
        /// </summary>
        public string ManualRetreatingFactionID { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        public Fleet AttackerFleet { get; set; }

        [PersistableIgnore]
        [ScriptArgument]
        public Fleet DefenderFleet { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string AttackerFactionInstanceID => AttackerOwnerInstanceID;

        public string AttackerOwnerInstanceID { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string DefenderFactionInstanceID => DefenderOwnerInstanceID;

        public string DefenderOwnerInstanceID { get; set; }

        [PersistableIgnore]
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }
        public string PlanetOwnerInstanceID { get; set; }
        public string AttackerRetreatPlanetInstanceID { get; set; }
        public string DefenderRetreatPlanetInstanceID { get; set; }

        [ScriptArgument, ScriptFilter]
        public BattleOutcome Winner { get; set; }
        public SideOutcome AttackerOutcome { get; set; }
        public SideOutcome DefenderOutcome { get; set; }
        public List<ShipDamageResult> ShipDamage { get; set; } = new List<ShipDamageResult>();
        public List<FighterLossResult> FighterLosses { get; set; } = new List<FighterLossResult>();
        public List<FighterRecoveryResult> FighterRecovery { get; set; } = new();

        [PersistableIgnore]
        public List<CombatUnitSnapshot> AttackingUnits { get; set; } =
            new List<CombatUnitSnapshot>();

        [PersistableIgnore]
        public List<CombatUnitSnapshot> DefendingUnits { get; set; } =
            new List<CombatUnitSnapshot>();

        [PersistableIgnore]
        public List<ISceneNode> WithdrawnUnits { get; set; } = new List<ISceneNode>();

        [PersistableMember]
        [PersistableCollectionItem(Name = "InstanceID")]
        internal List<string> WithdrawnUnitInstanceIDs { get; set; } = new();

        public int IterationsCompleted { get; set; }

        [PersistableIgnore]
        public List<GameResult> Events { get; set; } = new List<GameResult>();

        public CombatSide? WinningSide => GetWinningSide(Winner);

        public CombatSide? RemainingSide =>
            (AttackerOutcome == SideOutcome.Active, DefenderOutcome == SideOutcome.Active) switch
            {
                (true, false) => CombatSide.Attacker,
                (false, true) => CombatSide.Defender,
                _ => null,
            };

        /// <summary>
        /// Reads the recorded outcome of one participating side.
        /// </summary>
        /// <param name="side">The side identified by the encounter.</param>
        /// <returns>The side's recorded status.</returns>
        public SideOutcome GetOutcome(CombatSide? side) =>
            SelectOutcome(side, AttackerOutcome, DefenderOutcome);

        /// <summary>
        /// Translates a battle outcome into a participant identity.
        /// </summary>
        /// <param name="winner">The recorded battle outcome.</param>
        /// <returns>The winning side, or null for a draw.</returns>
        public static CombatSide? GetWinningSide(BattleOutcome winner) =>
            winner switch
            {
                BattleOutcome.Attacker => CombatSide.Attacker,
                BattleOutcome.Defender => CombatSide.Defender,
                _ => null,
            };

        /// <summary>
        /// Selects the appropriate participation outcome by side.
        /// </summary>
        /// <param name="side">The side identified by the encounter.</param>
        /// <param name="attacker">The attacker's recorded participation outcome.</param>
        /// <param name="defender">The defender's recorded participation outcome.</param>
        /// <returns>The recorded outcome, or Unknown for an unrecognized side.</returns>
        public static SideOutcome SelectOutcome(
            CombatSide? side,
            SideOutcome attacker,
            SideOutcome defender
        ) =>
            side switch
            {
                CombatSide.Attacker => attacker,
                CombatSide.Defender => defender,
                _ => SideOutcome.Unknown,
            };

        /// <summary>
        /// Finds the other participant in a two-sided battle.
        /// </summary>
        /// <param name="side">The side identified by the encounter.</param>
        /// <returns>The opposite side, or null when no side is given.</returns>
        public static CombatSide? OpposingSide(CombatSide? side) =>
            side switch
            {
                CombatSide.Attacker => CombatSide.Defender,
                CombatSide.Defender => CombatSide.Attacker,
                _ => null,
            };

        /// <summary>
        /// Reads the campaign owner recorded for a side.
        /// </summary>
        /// <param name="side">The side identified by the encounter.</param>
        /// <returns>The owner's instance ID, or null for an unrecognized side.</returns>
        internal string GetOwner(CombatSide side) =>
            side switch
            {
                CombatSide.Attacker => AttackerOwnerInstanceID,
                CombatSide.Defender => DefenderOwnerInstanceID,
                _ => null,
            };

        /// <summary>
        /// Finds the side whose recorded owner matches the supplied identifier.
        /// </summary>
        /// <param name="ownerInstanceID">The campaign faction's instance ID.</param>
        /// <returns>The represented side, or null when the faction did not participate.</returns>
        internal CombatSide? GetSideForOwner(string ownerInstanceID)
        {
            if (string.IsNullOrEmpty(ownerInstanceID))
                return null;
            if (ownerInstanceID == AttackerOwnerInstanceID)
                return CombatSide.Attacker;
            if (ownerInstanceID == DefenderOwnerInstanceID)
                return CombatSide.Defender;
            return null;
        }
    }

    /// <summary>
    /// Emitted when a combat encounter requires player input before the tick can continue.
    /// GameManager holds this as the pending combat decision until the player resolves it.
    /// </summary>
    public class PendingCombatResult : GameResult
    {
        public bool RequiresBothResponses { get; set; }
        public bool? AttackerRetreatResponse { get; set; }
        public bool? DefenderRetreatResponse { get; set; }
        public bool AttackerHasResponded => AttackerRetreatResponse.HasValue;
        public bool DefenderHasResponded => DefenderRetreatResponse.HasValue;
        public string AttackerOwnerInstanceID { get; set; }
        public string DefenderOwnerInstanceID { get; set; }
        public string PlanetInstanceID { get; set; }
        public bool AttackerCanRetreat { get; set; }
        public bool DefenderCanRetreat { get; set; }
    }

    /// <summary>
    /// Identifies the target policy selected for an orbital bombardment.
    /// </summary>
    public enum BombardmentType
    {
        Military,
        Civilian,
        General,
        DestroyPlanet,
    }

    /// <summary>
    /// Full detail of a bombardment run against a planet.
    /// </summary>
    [PersistableReadAlias("BombardmentCompleted", Deprecated = true)]
    public class BombardmentResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [ScriptArgument]
        public Faction AttackingFaction { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string AttackerFactionInstanceID => AttackerOwnerInstanceID;

        public string AttackerOwnerInstanceID { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string DefenderFactionInstanceID => DefenderOwnerInstanceID;

        public string DefenderOwnerInstanceID { get; set; }

        [ScriptArgument, ScriptFilter]
        public BombardmentType Type { get; set; }
        public int BombardmentStrength { get; set; }
        public int ShieldStrength { get; set; }
        public int StrikeAttempts { get; set; }
        public int SuccessfulStrikes { get; set; }
        public int EnergyCapacityDamage { get; set; }
        public int RawResourceDamage { get; set; }
        public bool HeadquartersDestroyed { get; set; }

        [ScriptArgument, ScriptFilter]
        public bool PlanetDestroyed { get; set; }
        public string PlanetDestroyerTypeID { get; set; }
        public int DefenseFireAbsorbedByShields { get; set; }
        public List<Regiment> DestroyedRegiments { get; set; } = new List<Regiment>();
        public List<Building> DestroyedBuildings { get; set; } = new List<Building>();
        public List<CapitalShip> DestroyedCapitalShips { get; set; } = new List<CapitalShip>();
        public List<CombatUnitSnapshot> AttackingUnits { get; set; } =
            new List<CombatUnitSnapshot>();
        public List<CombatUnitSnapshot> DefendingUnits { get; set; } =
            new List<CombatUnitSnapshot>();
        public List<ShipDamageResult> AttackerShipDamage { get; set; } =
            new List<ShipDamageResult>();
        public List<GameResult> Events { get; set; } = new List<GameResult>();
        public PlanetOwnershipChangedResult OwnershipChange { get; set; }
    }

    /// <summary>
    /// Outcome of a ground assault on a planet.
    /// </summary>
    [PersistableReadAlias("PlanetaryAssaultCompleted", Deprecated = true)]
    public class PlanetaryAssaultResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet Planet { get; set; }

        [ScriptArgument]
        public Faction AttackingFaction { get; set; }
        public List<Fleet> AttackingFleets { get; set; } = new List<Fleet>();

        [PersistableIgnore]
        [ScriptFilter]
        internal string AttackerFactionInstanceID => AttackerOwnerInstanceID;

        public string AttackerOwnerInstanceID { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal string DefenderFactionInstanceID => DefenderOwnerInstanceID;

        public string DefenderOwnerInstanceID { get; set; }

        [ScriptArgument, ScriptFilter]
        public bool Success { get; set; }

        [ScriptArgument, ScriptFilter]
        public bool BlockedByShields { get; set; }
        public int InitialAttackerRegimentCount { get; set; }
        public int RemainingAttackerRegimentCount { get; set; }
        public int InitialDefenderRegimentCount { get; set; }
        public int RemainingDefenderRegimentCount { get; set; }
        public int EnergyCapacityDamage { get; set; }
        public int AllocatedEnergyDamage { get; set; }
        public List<Regiment> DestroyedAttackerRegiments { get; set; } = new List<Regiment>();
        public List<Regiment> DestroyedDefenderRegiments { get; set; } = new List<Regiment>();
        public List<Building> CollateralDestroyedBuildings { get; set; } = new List<Building>();
        public List<Regiment> LandedRegiments { get; set; } = new List<Regiment>();
        public List<CombatUnitSnapshot> AttackingUnits { get; set; } =
            new List<CombatUnitSnapshot>();
        public List<CombatUnitSnapshot> DefendingUnits { get; set; } =
            new List<CombatUnitSnapshot>();
        public List<GameResult> Events { get; set; } = new List<GameResult>();
        public PlanetOwnershipChangedResult OwnershipChange { get; set; }
    }

    /// <summary>
    /// Units were lost during an evacuation.
    /// </summary>
    public class EvacuationLossesResult : GameResult
    {
        public Faction Faction { get; set; }
        public Planet Location { get; set; }
        public List<CapitalShip> LostShips { get; set; } = new List<CapitalShip>();
        public List<Starfighter> LostStarfighters { get; set; } = new List<Starfighter>();
        public List<Regiment> LostRegiments { get; set; } = new List<Regiment>();
    }

    #endregion

    #region Manufacturing

    /// <summary>
    /// A manufacturing queue became idle.
    /// </summary>
    public class ManufacturingIdleResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Planet ProductionPlanet { get; set; }

        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }

        [ScriptArgument, ScriptFilter]
        public ManufacturingType ManufacturingType { get; set; }
    }

    /// <summary>
    /// The remaining item count for a manufacturing queue changed.
    /// </summary>
    public class ManufacturingRemainingResult : GameResult
    {
        public Faction Faction { get; set; }
        public int RemainingCount { get; set; }
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// The required production point count for a manufacturing queue changed.
    /// </summary>
    public class ManufacturingPointsRequiredResult : GameResult
    {
        public Faction Faction { get; set; }
        public int RequiredPoints { get; set; }
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// The completed production point count for a manufacturing queue changed.
    /// </summary>
    public class ManufacturingPointsCompletedResult : GameResult
    {
        public Faction Faction { get; set; }
        public int Points { get; set; }
        public IGameEntity Context { get; set; }
    }

    /// <summary>
    /// A manufactured item was deployed to its destination.
    /// </summary>
    [PersistableReadAlias("ManufacturingCompleted", Deprecated = true)]
    public class ManufacturingDeployedResult : GameResult
    {
        [ScriptArgument, ScriptFilter]
        public Faction Faction { get; set; }

        [PersistableIgnore]
        [ScriptFilter]
        internal IGameEntity Unit => DeployedObject;

        [ScriptArgument]
        public IGameEntity DeployedObject { get; set; }

        [ScriptArgument, ScriptFilter]
        public IGameEntity Location { get; set; }
    }

    #endregion
}
