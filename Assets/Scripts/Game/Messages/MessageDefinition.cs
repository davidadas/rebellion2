using System;
using System.Collections.Generic;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Messages
{
    /// <summary>
    /// Selects either a themed message background key or an explicit content path.
    /// </summary>
    [PersistableObject]
    public sealed class MessageBackgroundImage
    {
        [PersistableAttribute]
        public string Key { get; set; }

        [PersistableAttribute]
        public string Path { get; set; }

        [PersistableAttribute]
        public string Binding { get; set; }
    }

    /// <summary>
    /// Selects an explicit audio asset used by an authored message.
    /// </summary>
    [PersistableObject]
    public sealed class MessageAudio
    {
        [PersistableAttribute]
        public string Path { get; set; }

        [PersistableAttribute]
        public string Binding { get; set; }
    }

    [PersistableObject]
    public sealed class MessageImage
    {
        [PersistableAttribute]
        public string Path { get; set; }
    }

    /// <summary>
    /// Selects an explicit officer recording or one of the subject officer's authored voice sets.
    /// </summary>
    [PersistableObject]
    public sealed class MessageOfficerVoice
    {
        [PersistableAttribute]
        public string Path { get; set; }

        [PersistableAttribute]
        public OfficerVoiceLineType? Preset { get; set; }

        /// <summary>
        /// Resolves the explicit recording or selects one recording from the officer's preset.
        /// </summary>
        /// <param name="officer">The officer.</param>
        /// <param name="provider">The provider.</param>
        /// <returns>The resolved path.</returns>
        public string ResolvePath(Officer officer, IRandomNumberProvider provider)
        {
            ValidateSource();
            if (!string.IsNullOrWhiteSpace(Path))
                return Path;
            return Preset.HasValue ? officer?.GetVoicePath(Preset.Value, provider) : null;
        }

        /// <summary>
        /// Checks that the voice settings use at most one source.
        /// </summary>
        internal void ValidateSource()
        {
            if (!string.IsNullOrWhiteSpace(Path) && Preset.HasValue)
                throw new InvalidOperationException(
                    "OfficerVoice requires exactly one of Path or Preset."
                );
        }
    }

    /// <summary>
    /// Selects the game result category that can produce a message.
    /// </summary>
    public enum MessageResultType
    {
        None,
        FleetArrived,
        FleetWaypointsCompleted,
        ShipsArrived,
        PersonnelArrived,
        PersonnelArrivedByOfficer,
        PersonnelArrivedByOfficerWithCompany,
        EmperorSeatOfPower,
        FacilityDeployed,
        CapitalShipDeployed,
        DeathStarDeployed,
        StarfighterDeployed,
        RegimentDeployed,
        FacilityLost,
        SmugglingLosses,
        SmugglingLossesEnded,
        SmugglingBenefits,
        SmugglingBenefitsEnded,
        ManufacturingIdle,
        MissionReport,
        EnemyMissionFoiled,
        OfficerRecruited,
        OfficerCaptured,
        EnemyOfficerCaptured,
        OfficerReleased,
        EnemyOfficerReleased,
        OfficerInjured,
        OfficerRecovered,
        OfficerKilled,
        TraitorDiscovered,
        ForceGrowth,
        ForceUserDiscovered,
        ForceUserDiscoveredByStudent,
        CapitalShipRepaired,
        StarfighterRepaired,
        SabotageStrike,
        ResearchComplete,
        ResearchExhausted,
        NearUprising,
        UprisingStarted,
        UprisingEnded,
        PlanetJoinedBySupport,
        PlanetJoinedEnemyBySupport,
        PlanetDeclaredNeutralityBySupport,
        PlanetCaptured,
        HeadquartersDestroyed,
        BlockadeInitiated,
        BlockadeDetected,
        EvacuationLosses,
        MaintenanceAutoscrap,
        RecruitmentExhausted,
        SpaceBattle,
        Bombardment,
        PlanetaryAssault,
        OfficerAssassinated,
        UnitsArrived,
        HeadquartersArrived,
        InformantsReport,
    }

    /// <summary>
    /// Selects the result outcome variant that can produce a message.
    /// </summary>
    public enum MessageResultOutcome
    {
        None,
        Success,
        Failed,
        Foiled,
        Victory,
        Defeat,
        Stalemate,
        NoLosses,
        TargetLosses,
        AttackerLosses,
        TargetKilled,
        Progress,
    }

    /// <summary>
    /// Selects the planet ownership variant that can produce a message.
    /// </summary>
    public enum MessagePlanetOwnership
    {
        None,
        Owned,
        Neutral,
    }

    /// <summary>
    /// Defines the templates, selectors, and image map for one generated message.
    /// </summary>
    public class MessageDefinition : BaseGameEntity
    {
        public MessageResultType ResultType { get; set; }
        public MessageResultOutcome Outcome { get; set; }
        public MessagePlanetOwnership PlanetOwnership { get; set; }
        public MessageType MessageType { get; set; }
        public MessageType? AboardShipMessageType { get; set; }
        public string MissionTypeID { get; set; }
        public MissionCompletionReason MissionCompletionReason { get; set; }
        public BuildingType BuildingType { get; set; }
        public ManufacturingType ManufacturingType { get; set; }
        public ResearchDiscipline ResearchDiscipline { get; set; }
        public string PlanetInstanceID { get; set; }
        public string PreviousOwnerInstanceID { get; set; }
        public string NewOwnerInstanceID { get; set; }
        public string FactionInstanceID { get; set; }
        public string GameObjectTypeID { get; set; }
        public bool PlanetDestroyed { get; set; }

        [PersistableIgnore]
        internal string[] SelectedBodySections { get; set; }

        public string Subject { get; set; }
        public string Body { get; set; }
        public string UnattributedSubject { get; set; }
        public string UnattributedBody { get; set; }
        public string DetailListHeaderTemplate { get; set; }
        public string DetailListItemTemplate { get; set; }
        public string PersonnelReturningTemplate { get; set; }
        public string PersonnelLostTemplate { get; set; }
        public string TargetJoinedTemplate { get; set; }
        public string TargetNeutralTemplate { get; set; }
        public bool ShowSubjectImage { get; set; }
        public MessageImage OverlayImage { get; set; }
        public MessageBackgroundImage BackgroundImage { get; set; }
        public Dictionary<string, string> ImagePaths { get; set; } =
            new Dictionary<string, string>();
        public string BackgroundAudioPath { get; set; }
        public Dictionary<string, string> BackgroundAudioPaths { get; set; } =
            new Dictionary<string, string>();
        public string OfficerVoicePath { get; set; }

        /// <summary>
        /// Resolves the definition's explicit illustration for a faction.
        /// </summary>
        /// <param name="factionID">The faction whose artwork should be used.</param>
        /// <returns>The faction illustration or the shared illustration path.</returns>
        public string GetDefaultImagePath(string factionID) =>
            !string.IsNullOrEmpty(factionID)
            && ImagePaths != null
            && ImagePaths.TryGetValue(factionID, out string image)
            && !string.IsNullOrEmpty(image)
                ? image
                : BackgroundImage?.Path;

        /// <summary>
        /// Selects the category for a unit based on its immediate attachment.
        /// </summary>
        /// <param name="parent">The parent of the unit being reported.</param>
        /// <returns>The configured category for the unit's placement.</returns>
        internal MessageType GetMessageType(ISceneNode parent) =>
            parent is CapitalShip ? AboardShipMessageType ?? MessageType : MessageType;
    }
}
