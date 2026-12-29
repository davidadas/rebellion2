using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Scripting;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Groups the image assets that define an officer's visual identity.
    /// </summary>
    [PersistableObject]
    public sealed class OfficerImageSet
    {
        public string BackgroundImagePath { get; set; }
        public string DisplayImagePath { get; set; }
        public string SmallDisplayImagePath { get; set; }
        public string MessageImagePath { get; set; }
        public string EncyclopediaImagePath { get; set; }
        public string InTransitSmallImagePath { get; set; }
        public string InTransitImagePath { get; set; }
        public string InjuredImagePath { get; set; }
        public string CapturedOverlayImagePath { get; set; }

        /// <summary>
        /// Creates an independent copy of this image set.
        /// </summary>
        /// <returns>The created copy.</returns>
        public OfficerImageSet CreateCopy() => (OfficerImageSet)MemberwiseClone();

        /// <summary>
        /// Applies non-null authored image paths over the current image set.
        /// </summary>
        /// <param name="authored">The image paths to apply.</param>
        public void MergeFrom(OfficerImageSet authored)
        {
            if (authored == null)
                return;
            BackgroundImagePath = authored.BackgroundImagePath ?? BackgroundImagePath;
            DisplayImagePath = authored.DisplayImagePath ?? DisplayImagePath;
            SmallDisplayImagePath = authored.SmallDisplayImagePath ?? SmallDisplayImagePath;
            MessageImagePath = authored.MessageImagePath ?? MessageImagePath;
            EncyclopediaImagePath = authored.EncyclopediaImagePath ?? EncyclopediaImagePath;
            InTransitSmallImagePath = authored.InTransitSmallImagePath ?? InTransitSmallImagePath;
            InTransitImagePath = authored.InTransitImagePath ?? InTransitImagePath;
            InjuredImagePath = authored.InjuredImagePath ?? InjuredImagePath;
            CapturedOverlayImagePath =
                authored.CapturedOverlayImagePath ?? CapturedOverlayImagePath;
        }

        /// <summary>
        /// Applies non-empty authored image paths over the current image set.
        /// </summary>
        /// <param name="authored">The image paths to apply.</param>
        public void MergeNonEmptyFrom(OfficerImageSet authored)
        {
            if (authored == null)
                return;
            BackgroundImagePath = Select(authored.BackgroundImagePath, BackgroundImagePath);
            DisplayImagePath = Select(authored.DisplayImagePath, DisplayImagePath);
            SmallDisplayImagePath = Select(authored.SmallDisplayImagePath, SmallDisplayImagePath);
            MessageImagePath = Select(authored.MessageImagePath, MessageImagePath);
            EncyclopediaImagePath = Select(authored.EncyclopediaImagePath, EncyclopediaImagePath);
            InTransitSmallImagePath = Select(
                authored.InTransitSmallImagePath,
                InTransitSmallImagePath
            );
            InTransitImagePath = Select(authored.InTransitImagePath, InTransitImagePath);
            InjuredImagePath = Select(authored.InjuredImagePath, InjuredImagePath);
            CapturedOverlayImagePath = Select(
                authored.CapturedOverlayImagePath,
                CapturedOverlayImagePath
            );

            static string Select(string alternate, string current) =>
                string.IsNullOrWhiteSpace(alternate) ? current : alternate;
        }

        /// <summary>
        /// Returns the configured image path for one artwork slot.
        /// </summary>
        /// <param name="slot">The artwork slot being queried.</param>
        /// <returns>The configured image address, or null when unset.</returns>
        public string GetPath(OfficerArtworkSlot slot) =>
            slot switch
            {
                OfficerArtworkSlot.Background => BackgroundImagePath,
                OfficerArtworkSlot.Display => DisplayImagePath,
                OfficerArtworkSlot.SmallDisplay => SmallDisplayImagePath,
                OfficerArtworkSlot.Message => MessageImagePath,
                OfficerArtworkSlot.Encyclopedia => EncyclopediaImagePath,
                OfficerArtworkSlot.InTransitSmall => InTransitSmallImagePath,
                OfficerArtworkSlot.InTransit => InTransitImagePath,
                OfficerArtworkSlot.Injured => InjuredImagePath,
                OfficerArtworkSlot.CapturedOverlay => CapturedOverlayImagePath,
                _ => throw new ArgumentOutOfRangeException(nameof(slot)),
            };

        /// <summary>
        /// Reports whether any artwork slot in this image set defines a non-empty path.
        /// </summary>
        /// <returns>True when at least one slot contains a path.</returns>
        public bool HasAnyPath() =>
            !string.IsNullOrWhiteSpace(BackgroundImagePath)
            || !string.IsNullOrWhiteSpace(DisplayImagePath)
            || !string.IsNullOrWhiteSpace(SmallDisplayImagePath)
            || !string.IsNullOrWhiteSpace(MessageImagePath)
            || !string.IsNullOrWhiteSpace(EncyclopediaImagePath)
            || !string.IsNullOrWhiteSpace(InTransitSmallImagePath)
            || !string.IsNullOrWhiteSpace(InTransitImagePath)
            || !string.IsNullOrWhiteSpace(InjuredImagePath)
            || !string.IsNullOrWhiteSpace(CapturedOverlayImagePath);
    }

    /// <summary>
    /// Identifies an officer artwork slot when resolving active or fallback images.
    /// </summary>
    public enum OfficerArtworkSlot
    {
        Background,
        Display,
        SmallDisplay,
        Message,
        Encyclopedia,
        InTransitSmall,
        InTransit,
        Injured,
        CapturedOverlay,
    }

    /// <summary>
    /// Groups the recordings an officer can use for simulation and message events.
    /// </summary>
    [PersistableObject]
    public sealed class OfficerVoiceSet
    {
        private static readonly OfficerVoiceLineType[] _voiceLineTypes = (OfficerVoiceLineType[])
            Enum.GetValues(typeof(OfficerVoiceLineType));

        [PersistableMember(Name = "Order")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> OrderPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "PersonnelArrived")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> PersonnelArrivedPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "MissionSuccess")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> MissionSuccessPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "MissionFailure")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> MissionFailurePaths { get; set; } = new List<string>();

        [PersistableMember(Name = "MissionAbort")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> MissionAbortPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "Released")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> ReleasedPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "Recovered")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> RecoveredPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "EnemyDetected")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> EnemyDetectedPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "ForceGrowth")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> ForceGrowthPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "ForceUserDiscovered")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> ForceUserDiscoveredPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "TraitorDiscovered")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> TraitorDiscoveredPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "RescueAttempt")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> RescueAttemptPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "RescueOrder")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> RescueOrderPaths { get; set; } = new List<string>();

        [PersistableMember(Name = "ForceDiscoveryReport")]
        [PersistableCollectionItem(Name = "Path")]
        public List<string> ForceDiscoveryReportPaths { get; set; } = new List<string>();

        /// <summary>
        /// Returns the configured asset paths for one voice-line category.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The requested paths.</returns>
        public IReadOnlyList<string> GetPaths(OfficerVoiceLineType type)
        {
            IReadOnlyList<string> paths = GetMutablePaths(type);
            return paths ?? Array.Empty<string>();
        }

        /// <summary>
        /// Creates an independent copy of this voice set.
        /// </summary>
        /// <returns>The created copy.</returns>
        public OfficerVoiceSet CreateCopy()
        {
            OfficerVoiceSet copy = new OfficerVoiceSet();
            foreach (OfficerVoiceLineType type in _voiceLineTypes)
            {
                List<string> paths = GetMutablePaths(type);
                List<string> destination = copy.GetMutablePaths(type);
                if (paths != null && destination != null)
                    destination.AddRange(paths);
            }
            return copy;
        }

        /// <summary>
        /// Replaces each voice category for which the authored set supplies at least one path.
        /// </summary>
        /// <param name="authored">The authored.</param>
        public void MergeFrom(OfficerVoiceSet authored)
        {
            if (authored == null)
                return;

            foreach (OfficerVoiceLineType type in _voiceLineTypes)
                ReplaceWhenAuthored(authored.GetMutablePaths(type), GetMutablePaths(type));
        }

        /// <summary>
        /// Returns the mutable collection that canonically stores one voice-line category.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The requested mutable paths.</returns>
        private List<string> GetMutablePaths(OfficerVoiceLineType type) =>
            type switch
            {
                OfficerVoiceLineType.Order => OrderPaths,
                OfficerVoiceLineType.PersonnelArrived => PersonnelArrivedPaths,
                OfficerVoiceLineType.MissionSuccess => MissionSuccessPaths,
                OfficerVoiceLineType.MissionFailure => MissionFailurePaths,
                OfficerVoiceLineType.MissionAbort => MissionAbortPaths,
                OfficerVoiceLineType.Released => ReleasedPaths,
                OfficerVoiceLineType.Recovered => RecoveredPaths,
                OfficerVoiceLineType.EnemyDetected => EnemyDetectedPaths,
                OfficerVoiceLineType.ForceGrowth => ForceGrowthPaths,
                OfficerVoiceLineType.ForceUserDiscovered => ForceUserDiscoveredPaths,
                OfficerVoiceLineType.TraitorDiscovered => TraitorDiscoveredPaths,
                OfficerVoiceLineType.RescueAttempt => RescueAttemptPaths,
                OfficerVoiceLineType.RescueOrder => RescueOrderPaths,
                OfficerVoiceLineType.ForceDiscoveryReport => ForceDiscoveryReportPaths,
                _ => null,
            };

        /// <summary>
        /// Replaces a destination category only when authored paths are present.
        /// </summary>
        /// <param name="authored">The authored.</param>
        /// <param name="destination">The destination.</param>
        private static void ReplaceWhenAuthored(List<string> authored, List<string> destination)
        {
            if (authored == null || authored.Count == 0)
                return;

            destination.Clear();
            destination.AddRange(authored);
        }
    }

    /// <summary>
    /// Identifies the authored behavior controlling an officer's AI assignments.
    /// </summary>
    public enum OfficerAIBehaviorType
    {
        HoldPosition,
    }

    /// <summary>
    /// Configures an officer's AI behavior while every authored condition is satisfied.
    /// </summary>
    [PersistableObject]
    public sealed class OfficerAIBehavior
    {
        [PersistableAttribute]
        public OfficerAIBehaviorType Type { get; set; }

        public List<GameConditional> Conditionals { get; set; } = new List<GameConditional>();
    }

    /// <summary>
    /// Defines the command rank levels an officer can hold.
    /// </summary>
    public enum OfficerRank
    {
        None = 0,
        Commander = 1,
        Admiral = 2,
        General = 3,
    }

    /// <summary>
    /// Defines the display labels assigned to Force-rating thresholds.
    /// </summary>
    public enum ForceRankLabel
    {
        None,
        Novice,
        Trainee,
        ForceStudent,
        ForceKnight,
        ForceMaster,
    }

    public enum OfficerVoiceLineType
    {
        Order,
        PersonnelArrived,
        MissionSuccess,
        MissionFailure,
        MissionAbort,
        Released,
        Recovered,
        EnemyDetected,
        ForceGrowth,
        ForceUserDiscovered,
        TraitorDiscovered,
        RescueAttempt,
        RescueOrder,
        ForceDiscoveryReport,
    }

    /// <summary>
    /// Represents an officer that can be used in missions.
    /// </summary>
    public class Officer : LeafNode, IMissionParticipant, IMovable, IEncyclopediaSource
    {
        private const int _percentageScale = 100;

        private static readonly ForceRankLabel[] _forceRankArtworkTiers =
        {
            ForceRankLabel.Trainee,
            ForceRankLabel.ForceStudent,
            ForceRankLabel.ForceKnight,
            ForceRankLabel.ForceMaster,
        };

        [PersistableIgnore]
        private IReadOnlyDictionary<string, OfficerTraitDefinition> _traitDefinitions;

        [PersistableMember(Name = nameof(CanBetray))]
        private bool _canBetray;

        [PersistableMember(Name = nameof(Loyalty))]
        private int _loyalty;

        [PersistableMember(Name = nameof(ForceValue))]
        private int _forceValue;

        [PersistableMember(Name = nameof(ForceTrainingAdjustment))]
        private int _forceTrainingAdjustment;

        [PersistableMember(Name = "HealingProgress")]
        private int? _healingProgress;

        [PersistableMember(Name = "ImageSet")]
        private OfficerImageSet _defaultImageSet;

        [PersistableMember(Name = "TraineeImageSet")]
        private OfficerImageSet _traineeImageSet;

        [PersistableMember(Name = "StudentImageSet")]
        private OfficerImageSet _studentImageSet;

        [PersistableMember(Name = "KnightImageSet")]
        private OfficerImageSet _knightImageSet;

        [PersistableMember(Name = "MasterImageSet")]
        private OfficerImageSet _masterImageSet;

        [PersistableIgnore]
        private GameConfig.JediConfig _forceRules;

        public string EncyclopediaImagePath { get; set; }
        public List<EncyclopediaEntryStat> EncyclopediaStats { get; set; }
        public string EncyclopediaDescription { get; set; }

        // Research Info.
        public int ShipResearch { get; set; }
        public int TroopResearch { get; set; }
        public int FacilityResearch { get; set; }

        // Discovery stays with the receiving faction after later ownership changes.
        [PersistableMember(Name = "ArrivalFactionInstanceID")]
        internal string ArrivalFactionInstanceID;

        // Officer Info.
        public bool IsMain { get; set; }

        /// <summary>
        /// Gets or sets the authored roster order used to choose a trainer and break equal training scores.
        /// </summary>
        public int RosterOrder { get; set; }

        public bool IsRecruitable { get; set; }
        public List<string> RecruitingFactionInstanceIDs { get; set; }

        public bool IsCaptured { get; set; }
        public string CaptorInstanceID { get; set; }
        public bool CanEscape { get; set; }
        public int NextEscapeAttemptTick { get; set; }
        public bool IsKilled { get; set; }

        /// <summary>
        /// Gets whether this officer's loyalty can change and permit betrayal.
        /// </summary>
        public bool CanBetray => _canBetray;

        /// <summary>
        /// Gets this officer's current loyalty.
        /// </summary>
        public int Loyalty => _loyalty;

        // Injury Info.
        public int InjuryPoints { get; set; }

        // Force Info.
        public int JediProbability { get; set; }
        public int JediLevel { get; set; }
        public int JediLevelVariance { get; set; }
        public bool IsJediTrainer { get; set; }
        public bool GrowsForceOnMission { get; set; }

        /// <summary>
        /// Gets or sets additional discovery requirements evaluated with the scanning officer
        /// available in the <c>$discoverer</c> binding.
        /// </summary>
        public List<GameConditional> ForceDiscoveryConditionals { get; set; } =
            new List<GameConditional>();

        [PersistableIgnore]
        public bool IsKnownJedi { get; set; }

        public bool IsForceSensitive { get; set; }
        public bool IsForceEligible { get; set; }

        /// <summary>
        /// Gets or sets the stored signed 16-bit Force experience value.
        /// </summary>
        [PersistableIgnore]
        public int ForceValue
        {
            get => unchecked((short)_forceValue);
            set
            {
                int stored = unchecked((short)value);
                if (ForceValue == stored)
                    return;
                _forceValue = stored;
            }
        }

        /// <summary>
        /// Gets or sets the stored signed 16-bit Force training adjustment.
        /// </summary>
        [PersistableIgnore]
        public int ForceTrainingAdjustment
        {
            get => unchecked((short)_forceTrainingAdjustment);
            set
            {
                int stored = unchecked((short)value);
                if (ForceTrainingAdjustment == stored)
                    return;
                _forceTrainingAdjustment = stored;
            }
        }

        [PersistableIgnore]
        public int ForceRank => unchecked((short)(ForceValue + ForceTrainingAdjustment));

        [PersistableIgnore]
        public bool IsDiscoveringForceUser
        {
            get => _isDiscoveringForceUser;
            internal set => _isDiscoveringForceUser = value;
        }

        [PersistableMember(Name = nameof(IsDiscoveringForceUser))]
        private bool _isDiscoveringForceUser;

        /// <summary>
        /// Gets or sets the next campaign tick when an enabled discovery scan may run.
        /// </summary>
        [PersistableIgnore]
        public int NextForceDiscoveryTick
        {
            get => _nextForceDiscoveryTick ?? 0;
            set => _nextForceDiscoveryTick = value;
        }

        [PersistableMember(Name = nameof(NextForceDiscoveryTick))]
        private int? _nextForceDiscoveryTick;

        /// <summary>
        /// Gets or sets the saved insertion order used when discovery scans share a due tick.
        /// </summary>
        public long ForceDiscoveryOrder { get; set; }

        // Rank Info.
        public OfficerRank[] AllowedRanks { get; set; }
        public OfficerRank CurrentRank { get; set; }

        // Owner Info.
        public string InitialParentTypeID { get; set; }
        public string InitialParentInstanceID { get; set; }

        // Variance Info.
        [PersistableIgnore]
        public int DiplomacyVariance { get; set; }

        [PersistableIgnore]
        public int EspionageVariance { get; set; }

        [PersistableIgnore]
        public int CombatVariance { get; set; }

        [PersistableIgnore]
        public int LeadershipVariance { get; set; }

        [PersistableIgnore]
        public int LoyaltyVariance { get; set; }

        [PersistableIgnore]
        public int FacilityResearchVariance { get; set; }

        [PersistableIgnore]
        public int TroopResearchVariance { get; set; }

        [PersistableIgnore]
        public int ShipResearchVariance { get; set; }

        // Movement Info.
        public MovementState Movement { get; set; }

        /// <summary>
        /// Identifies the surface this officer must leave once the local battle has settled.
        /// </summary>
        [PersistableAttribute]
        internal string PendingEvacuationPlanetInstanceID { get; set; }

        public bool IsRetired { get; set; }
        public string MissionReturnParentInstanceID { get; set; }
        public string MissionReturnLocationInstanceID { get; set; }
        public string BackgroundImagePath { get; set; }
        public OfficerVoiceSet VoiceSet { get; set; }

        [PersistableIgnore]
        public bool UsesForceRankImageSet
        {
            get
            {
                ForceRankLabel activeRank = GetActiveForceRankLabel();
                if (activeRank < ForceRankLabel.Trainee)
                    return false;
                foreach (ForceRankLabel tier in _forceRankArtworkTiers)
                {
                    if (tier > activeRank)
                        break;
                    if (GetStoredForceRankImageSet(tier)?.HasAnyPath() == true)
                        return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Gets or sets content-only AI configuration; saved officers use the active catalog instead.
        /// </summary>
        [PersistableIgnore]
        public OfficerAIBehavior AIBehavior { get; set; }

        [PersistableCollectionItem(Name = "TraitID")]
        public List<string> Traits { get; set; }

        [PersistableCollectionItem(Name = "Grant")]
        public List<OfficerTraitGrant> TraitGrants { get; set; }

        // Mission rating info.
        public Dictionary<SkillRating, int> Ratings { get; set; }
        public bool CanImproveMissionRating => true;

        /// <summary>
        /// Returns the officer's current command title and display name.
        /// </summary>
        /// <returns>The command-qualified name, or the authored name when unassigned.</returns>
        public override string GetDisplayName()
        {
            string name = base.GetDisplayName();
            if (CurrentRank == OfficerRank.None || string.IsNullOrWhiteSpace(name))
                return name;

            string title = CurrentRank switch
            {
                OfficerRank.Commander => "Commander",
                OfficerRank.Admiral => "Admiral",
                OfficerRank.General => "General",
                _ => string.Empty,
            };
            if (title.Length == 0)
                return name;

            string commandName = GetCommandName(name);
            return string.IsNullOrWhiteSpace(commandName) ? name : $"{title} {commandName}";
        }

        /// <summary>
        /// Converts an authored character name to the surname-style command name, such as Wedge
        /// Antilles becoming Antilles and Garm Bel Iblis becoming Bel Iblis.
        /// </summary>
        /// <param name="name">The authored officer name.</param>
        /// <returns>The name portion displayed after a command title.</returns>
        private static string GetCommandName(string name)
        {
            string commandName = name.Trim();
            string[] existingTitles = { "Commander ", "Admiral ", "General " };
            foreach (string existingTitle in existingTitles)
            {
                if (!commandName.StartsWith(existingTitle, StringComparison.OrdinalIgnoreCase))
                    continue;

                commandName = commandName.Substring(existingTitle.Length).TrimStart();
                break;
            }

            int firstSpace = commandName.IndexOf(' ');
            return firstSpace < 0 ? commandName : commandName.Substring(firstSpace + 1).TrimStart();
        }

        /// <summary>
        /// Returns the officer's active Force rank label when Force potential is revealed and rules are bound.
        /// </summary>
        /// <returns>The active Force rank label, or <see cref="ForceRankLabel.None"/> when inactive.</returns>
        public ForceRankLabel GetActiveForceRankLabel() =>
            !IsForceSensitive || !IsForceEligible || _forceRules == null
                ? ForceRankLabel.None
                : _forceRules.GetRankLabel(ForceRank);

        /// <summary>
        /// Returns the officer's default image set, merging base properties with any scripted overrides.
        /// </summary>
        /// <returns>An independent image set representing the officer's non-Force-rank artwork.</returns>
        public OfficerImageSet GetDefaultImageSet()
        {
            OfficerImageSet images = new OfficerImageSet
            {
                BackgroundImagePath = BackgroundImagePath,
                DisplayImagePath = DisplayImagePath,
                SmallDisplayImagePath = SmallDisplayImagePath,
                MessageImagePath = MessageImagePath,
                EncyclopediaImagePath = EncyclopediaImagePath,
                InTransitSmallImagePath = InTransitSmallImagePath,
                InTransitImagePath = InTransitImagePath,
                InjuredImagePath = InjuredImagePath,
                CapturedOverlayImagePath = CapturedOverlayImagePath,
            };
            images.MergeFrom(_defaultImageSet);
            return images;
        }

        /// <summary>
        /// Returns the officer's active image set, cascading Force-rank overrides up to the current rank.
        /// </summary>
        /// <returns>An independent image set for the officer's current state.</returns>
        public OfficerImageSet GetImageSet()
        {
            OfficerImageSet images = GetDefaultImageSet();
            ForceRankLabel activeRank = GetActiveForceRankLabel();
            foreach (ForceRankLabel tier in _forceRankArtworkTiers)
            {
                if (tier > activeRank)
                    break;
                images.MergeNonEmptyFrom(GetStoredForceRankImageSet(tier));
            }
            return images;
        }

        /// <summary>
        /// Returns the active image path for the specified artwork slot.
        /// </summary>
        /// <param name="slot">The artwork slot being resolved.</param>
        /// <returns>The active image address, or null when unset.</returns>
        public string GetImagePath(OfficerArtworkSlot slot) => GetImageSet().GetPath(slot);

        /// <summary>
        /// Returns whether the officer has an active Force-rank override for the specified artwork slot.
        /// </summary>
        /// <param name="slot">The artwork slot being queried.</param>
        /// <returns>True when an eligible tier at or below the active rank defines a non-empty path.</returns>
        public bool HasForceRankImagePath(OfficerArtworkSlot slot)
        {
            ForceRankLabel activeRank = GetActiveForceRankLabel();
            foreach (ForceRankLabel tier in _forceRankArtworkTiers)
            {
                if (tier > activeRank)
                    break;
                if (!string.IsNullOrWhiteSpace(GetStoredForceRankImageSet(tier)?.GetPath(slot)))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Returns distinct non-empty candidate paths for an artwork slot from highest active tier down to default.
        /// </summary>
        /// <param name="slot">The artwork slot being resolved.</param>
        /// <returns>Ordered candidate image addresses for fallback loading.</returns>
        public IReadOnlyList<string> GetImagePathCandidates(OfficerArtworkSlot slot)
        {
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            ForceRankLabel activeRank = GetActiveForceRankLabel();
            for (int index = _forceRankArtworkTiers.Length - 1; index >= 0; index--)
            {
                ForceRankLabel tier = _forceRankArtworkTiers[index];
                if (tier > activeRank)
                    continue;
                string path = GetStoredForceRankImageSet(tier)?.GetPath(slot);
                if (!string.IsNullOrWhiteSpace(path) && seen.Add(path))
                    candidates.Add(path);
            }
            string defaultPath = GetDefaultImageSet().GetPath(slot);
            if (!string.IsNullOrWhiteSpace(defaultPath) && seen.Add(defaultPath))
                candidates.Add(defaultPath);
            return candidates;
        }

        /// <summary>
        /// Gets the next fallback image when an active Force-rank artwork reference cannot be loaded.
        /// </summary>
        /// <param name="slot">The artwork slot being displayed.</param>
        /// <returns>The next fallback image address, or null when no Force-rank override or fallback exists.</returns>
        public string GetFallbackImagePath(OfficerArtworkSlot slot)
        {
            if (!HasForceRankImagePath(slot))
                return null;
            IReadOnlyList<string> candidates = GetImagePathCandidates(slot);
            return candidates.Count > 1 ? candidates[1] : null;
        }

        /// <summary>
        /// Returns an independent copy of the stored artwork set for a Force rank tier.
        /// </summary>
        /// <param name="rank">The Force rank tier being queried.</param>
        /// <returns>A copy of the stored image set, or null when unset or unsupported.</returns>
        public OfficerImageSet GetForceRankImageSet(ForceRankLabel rank) =>
            GetStoredForceRankImageSet(rank)?.CreateCopy();

        /// <summary>
        /// Stores an independent copy of the artwork set for one supported Force rank tier.
        /// </summary>
        /// <param name="rank">The Force rank tier to update.</param>
        /// <param name="imageSet">The rank image set, or null to clear it.</param>
        public void SetForceRankImageSet(ForceRankLabel rank, OfficerImageSet imageSet)
        {
            OfficerImageSet copy = imageSet?.CreateCopy();
            switch (rank)
            {
                case ForceRankLabel.Trainee:
                    _traineeImageSet = copy;
                    break;
                case ForceRankLabel.ForceStudent:
                    _studentImageSet = copy;
                    break;
                case ForceRankLabel.ForceKnight:
                    _knightImageSet = copy;
                    break;
                case ForceRankLabel.ForceMaster:
                    _masterImageSet = copy;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(rank));
            }
        }

        /// <summary>
        /// Merges authored image-set overrides into the officer's active image paths.
        /// </summary>
        /// <param name="authored">The image paths to apply.</param>
        public void ApplyImageSet(OfficerImageSet authored)
        {
            if (authored == null)
                return;
            _defaultImageSet ??= new OfficerImageSet();
            _defaultImageSet.MergeFrom(authored);
            BackgroundImagePath = authored.BackgroundImagePath ?? BackgroundImagePath;
            DisplayImagePath = authored.DisplayImagePath ?? DisplayImagePath;
            SmallDisplayImagePath = authored.SmallDisplayImagePath ?? SmallDisplayImagePath;
            MessageImagePath = authored.MessageImagePath ?? MessageImagePath;
            EncyclopediaImagePath = authored.EncyclopediaImagePath ?? EncyclopediaImagePath;
            InTransitSmallImagePath = authored.InTransitSmallImagePath ?? InTransitSmallImagePath;
            InTransitImagePath = authored.InTransitImagePath ?? InTransitImagePath;
            InjuredImagePath = authored.InjuredImagePath ?? InjuredImagePath;
            CapturedOverlayImagePath =
                authored.CapturedOverlayImagePath ?? CapturedOverlayImagePath;
            ForceRankLabel activeRank = GetActiveForceRankLabel();
            foreach (ForceRankLabel tier in _forceRankArtworkTiers)
            {
                if (tier > activeRank)
                    break;
                GetStoredForceRankImageSet(tier)?.MergeFrom(authored);
            }
        }

        /// <summary>
        /// Returns the stored Force-rank artwork set for one tier without copying.
        /// </summary>
        /// <param name="rank">The Force rank tier being queried.</param>
        /// <returns>The stored image set, or null for unsupported or unset tiers.</returns>
        private OfficerImageSet GetStoredForceRankImageSet(ForceRankLabel rank) =>
            rank switch
            {
                ForceRankLabel.Trainee => _traineeImageSet,
                ForceRankLabel.ForceStudent => _studentImageSet,
                ForceRankLabel.ForceKnight => _knightImageSet,
                ForceRankLabel.ForceMaster => _masterImageSet,
                _ => null,
            };

        /// <summary>
        /// Returns whether this officer can perform a mission type.
        /// </summary>
        /// <param name="missionTypeId">The mission type ID to inspect.</param>
        /// <returns>True if the officer can perform the mission type.</returns>
        public bool CanPerformMission(string missionTypeId) =>
            missionTypeId != ReconnaissanceMission.MissionTypeID;

        /// <summary>
        /// Creates an officer with the default state used for gameplay and deserialization.
        /// </summary>
        public Officer()
            : this(initializeDefaultState: true) { }

        /// <summary>
        /// Creates an officer with optional defaults before copied state is populated.
        /// </summary>
        /// <param name="initializeDefaultState">Whether to initialize fresh state instead of leaving it for the copy pipeline.</param>
        private Officer(bool initializeDefaultState)
        {
            if (!initializeDefaultState)
                return;

            _traitDefinitions = new Dictionary<string, OfficerTraitDefinition>(
                StringComparer.Ordinal
            );
            EncyclopediaStats = new List<EncyclopediaEntryStat>();
            RecruitingFactionInstanceIDs = new List<string>();
            VoiceSet = new OfficerVoiceSet();
            _defaultImageSet = new OfficerImageSet();
            Traits = new List<string>();
            TraitGrants = new List<OfficerTraitGrant>();
            Ratings = new Dictionary<SkillRating, int>
            {
                { SkillRating.Diplomacy, 0 },
                { SkillRating.Espionage, 0 },
                { SkillRating.Combat, 0 },
                { SkillRating.Leadership, 0 },
            };
        }

        /// <summary>
        /// Applies a signed loyalty adjustment when this officer's loyalty can change.
        /// </summary>
        /// <param name="adjustment">The signed amount to apply.</param>
        /// <returns>True when the stored loyalty changed; otherwise false.</returns>
        public bool TryAdjustLoyalty(int adjustment) =>
            adjustment != 0 && TrySetLoyalty((long)_loyalty + adjustment);

        /// <summary>
        /// Stores a requested loyalty value within its allowed range when the officer can betray.
        /// </summary>
        /// <param name="loyalty">The requested loyalty before clamping.</param>
        /// <returns>Whether the stored loyalty changed.</returns>
        internal bool TrySetLoyalty(long loyalty)
        {
            if (!CanBetray)
                return false;

            int adjustedLoyalty = (int)Math.Clamp(loyalty, 0L, 100L);
            if (adjustedLoyalty == _loyalty)
                return false;

            _loyalty = adjustedLoyalty;
            return true;
        }

        /// <summary>
        /// Creates an officer for copying, retaining default state for derived factory callers.
        /// </summary>
        /// <returns>The created node copy.</returns>
        protected override BaseSceneNode CreateNodeCopy() =>
            GetType() == typeof(Officer)
                ? new Officer(initializeDefaultState: false)
                : new Officer();

        /// <summary>
        /// Copies officer state into an empty destination.
        /// </summary>
        /// <param name="destination">The destination.</param>
        protected override void CopyStateTo(BaseSceneNode destination)
        {
            base.CopyStateTo(destination);
            Officer copy = (Officer)destination;
            ((IEncyclopediaSource)this).CopyEncyclopediaStateTo(copy);
            copy.ShipResearch = ShipResearch;
            copy.TroopResearch = TroopResearch;
            copy.FacilityResearch = FacilityResearch;
            copy.ArrivalFactionInstanceID = ArrivalFactionInstanceID;
            copy.IsMain = IsMain;
            copy.RosterOrder = RosterOrder;
            copy.IsRecruitable = IsRecruitable;
            copy.RecruitingFactionInstanceIDs = new List<string>(RecruitingFactionInstanceIDs);
            copy.IsCaptured = IsCaptured;
            copy.CaptorInstanceID = CaptorInstanceID;
            copy.CanEscape = CanEscape;
            copy.NextEscapeAttemptTick = NextEscapeAttemptTick;
            copy.IsKilled = IsKilled;
            copy._canBetray = _canBetray;
            copy._loyalty = _loyalty;
            copy.InjuryPoints = InjuryPoints;
            copy._healingProgress = _healingProgress;
            copy.JediProbability = JediProbability;
            copy.JediLevel = JediLevel;
            copy.JediLevelVariance = JediLevelVariance;
            copy.IsJediTrainer = IsJediTrainer;
            copy.GrowsForceOnMission = GrowsForceOnMission;
            copy.ForceDiscoveryConditionals = new List<GameConditional>(ForceDiscoveryConditionals);
            copy.IsKnownJedi = IsKnownJedi;
            copy.IsForceSensitive = IsForceSensitive;
            copy.IsForceEligible = IsForceEligible;
            copy._forceValue = _forceValue;
            copy._forceTrainingAdjustment = _forceTrainingAdjustment;
            copy._forceRules = _forceRules;
            copy._isDiscoveringForceUser = _isDiscoveringForceUser;
            copy._nextForceDiscoveryTick = _nextForceDiscoveryTick;
            copy.ForceDiscoveryOrder = ForceDiscoveryOrder;
            copy.AllowedRanks = AllowedRanks?.ToArray();
            copy.CurrentRank = CurrentRank;
            copy.InitialParentTypeID = InitialParentTypeID;
            copy.InitialParentInstanceID = InitialParentInstanceID;
            copy.DiplomacyVariance = DiplomacyVariance;
            copy.EspionageVariance = EspionageVariance;
            copy.CombatVariance = CombatVariance;
            copy.LeadershipVariance = LeadershipVariance;
            copy.LoyaltyVariance = LoyaltyVariance;
            copy.FacilityResearchVariance = FacilityResearchVariance;
            copy.TroopResearchVariance = TroopResearchVariance;
            copy.ShipResearchVariance = ShipResearchVariance;
            copy.Movement = Movement?.CreateCopy();
            copy.PendingEvacuationPlanetInstanceID = PendingEvacuationPlanetInstanceID;
            copy.IsRetired = IsRetired;
            copy.MissionReturnParentInstanceID = MissionReturnParentInstanceID;
            copy.MissionReturnLocationInstanceID = MissionReturnLocationInstanceID;
            copy.BackgroundImagePath = BackgroundImagePath;
            copy.VoiceSet = VoiceSet?.CreateCopy();
            copy._defaultImageSet = _defaultImageSet?.CreateCopy();
            copy._traineeImageSet = _traineeImageSet?.CreateCopy();
            copy._studentImageSet = _studentImageSet?.CreateCopy();
            copy._knightImageSet = _knightImageSet?.CreateCopy();
            copy._masterImageSet = _masterImageSet?.CreateCopy();
            copy.Traits = new List<string>(Traits);
            copy.TraitGrants = TraitGrants.ConvertAll(grant => new OfficerTraitGrant
            {
                TraitID = grant.TraitID,
                SourceID = grant.SourceID,
            });
            copy._traitDefinitions = _traitDefinitions;
            copy.Ratings = new Dictionary<SkillRating, int>(Ratings);
        }

        /// <summary>
        /// Connects this officer to the validated trait definitions for the active content pack.
        /// </summary>
        /// <param name="traitDefinitions">The definitions indexed by trait identifier.</param>
        internal void BindTraitDefinitions(
            IReadOnlyDictionary<string, OfficerTraitDefinition> traitDefinitions
        )
        {
            _traitDefinitions =
                traitDefinitions ?? throw new ArgumentNullException(nameof(traitDefinitions));
        }

        /// <summary>
        /// Restores the content catalog's rule governing loyalty changes and betrayal.
        /// </summary>
        /// <param name="canBetray">Whether the authored officer permits loyalty changes.</param>
        internal void BindLoyaltyProtection(bool canBetray) => _canBetray = canBetray;

        /// <summary>
        /// Applies the configured Force discovery and healing thresholds.
        /// </summary>
        /// <param name="rules">The current campaign's Force rules.</param>
        internal void BindForceRules(GameConfig.JediConfig rules) =>
            _forceRules = rules ?? throw new ArgumentNullException(nameof(rules));

        /// <summary>
        /// Restores a missing deadline for a saved scanner.
        /// </summary>
        /// <param name="nextTick">The next scan tick assigned by the campaign.</param>
        internal void RestoreForceDiscoveryTick(int nextTick)
        {
            if (IsDiscoveringForceUser && !_nextForceDiscoveryTick.HasValue)
                NextForceDiscoveryTick = nextTick;
        }

        /// <summary>
        /// Checks whether the officer is available to discover hidden Force users.
        /// </summary>
        /// <param name="threshold">The campaign's minimum Force rank for a trainer to scan.</param>
        /// <returns>Whether this officer can scan at the current location.</returns>
        internal bool CanDiscoverForceUsers(int threshold) =>
            IsJediTrainer
            && ForceRank >= threshold
            && !IsCaptured
            && !IsKilled
            && !IsOnMission()
            && ((IMovable)this).GetTransitMovement() == null
            && IsActive();

        /// <summary>
        /// Grants a trait from one stable gameplay source without duplicating that assignment.
        /// </summary>
        /// <param name="traitID">The content-authored trait identifier.</param>
        /// <param name="sourceID">The source that owns the assignment.</param>
        /// <returns>True when a new grant was recorded; otherwise false.</returns>
        internal bool GrantTrait(string traitID, string sourceID)
        {
            RequireTraitDefinition(traitID);
            if (string.IsNullOrWhiteSpace(sourceID))
                throw new ArgumentException(
                    "A trait grant requires a source ID.",
                    nameof(sourceID)
                );
            if (
                TraitGrants.Any(grant =>
                    string.Equals(grant.TraitID, traitID, StringComparison.Ordinal)
                    && string.Equals(grant.SourceID, sourceID, StringComparison.Ordinal)
                )
            )
                return false;

            TraitGrants.Add(new OfficerTraitGrant { TraitID = traitID, SourceID = sourceID });
            return true;
        }

        /// <summary>
        /// Removes the assignment owned by one gameplay source.
        /// </summary>
        /// <param name="traitID">The content-authored trait identifier.</param>
        /// <param name="sourceID">The source that owns the assignment.</param>
        /// <returns>True when an existing grant was removed; otherwise false.</returns>
        internal bool RevokeTrait(string traitID, string sourceID)
        {
            RequireTraitDefinition(traitID);
            if (string.IsNullOrWhiteSpace(sourceID))
                throw new ArgumentException(
                    "A trait grant requires a source ID.",
                    nameof(sourceID)
                );

            return TraitGrants.RemoveAll(grant =>
                    string.Equals(grant.TraitID, traitID, StringComparison.Ordinal)
                    && string.Equals(grant.SourceID, sourceID, StringComparison.Ordinal)
                ) > 0;
        }

        /// <summary>
        /// Applies active travel-time modifiers to an unmodified journey duration.
        /// </summary>
        /// <param name="baseTicks">The journey duration before trait adjustments.</param>
        /// <returns>The duration after percentage and flat adjustments.</returns>
        public int GetPersonnelTravelTime(int baseTicks)
        {
            TryGetTraitAdjustment(
                OfficerTraitStat.PersonnelTravelTime,
                baseTicks,
                out int adjustment
            );
            return checked(baseTicks + adjustment);
        }

        /// <summary>
        /// Evaluates the active group travel-time modifiers supplied by this officer.
        /// </summary>
        /// <param name="baseTicks">The journey duration before trait adjustments.</param>
        /// <param name="travelTicks">The adjusted duration, or the base duration when none apply.</param>
        /// <returns>Whether the officer supplies a group travel modifier.</returns>
        internal bool TryGetSharedPersonnelTravelTime(int baseTicks, out int travelTicks)
        {
            bool applies = TryGetTraitAdjustment(
                OfficerTraitStat.PersonnelTravelTime,
                baseTicks,
                out int adjustment,
                OfficerTraitModifierScope.Group
            );
            travelTicks = checked(baseTicks + adjustment);
            return applies;
        }

        /// <summary>
        /// Returns the officer's stored value for the specified rating.
        /// </summary>
        /// <param name="rating">The rating to query.</param>
        /// <returns>The stored rating value.</returns>
        public int GetBaseRating(SkillRating rating)
        {
            return rating switch
            {
                SkillRating.ShipResearch => ShipResearch,
                SkillRating.TroopResearch => TroopResearch,
                SkillRating.FacilityResearch => FacilityResearch,
                SkillRating.None => 0,
                _ => Ratings.TryGetValue(rating, out int value) ? value : 0,
            };
        }

        /// <summary>
        /// Sets the officer's stored value for the specified rating.
        /// </summary>
        /// <param name="rating">The rating to update.</param>
        /// <param name="value">The new rating value.</param>
        /// <returns>The stored rating value.</returns>
        public int SetBaseRating(SkillRating rating, int value)
        {
            switch (rating)
            {
                case SkillRating.ShipResearch:
                    ShipResearch = value;
                    return value;
                case SkillRating.TroopResearch:
                    TroopResearch = value;
                    return value;
                case SkillRating.FacilityResearch:
                    FacilityResearch = value;
                    return value;
                case SkillRating.None:
                    return 0;
                default:
                    Ratings[rating] = value;
                    return value;
            }
        }

        /// <summary>
        /// Returns the officer's current value for the specified rating.
        /// </summary>
        /// <param name="rating">The rating to query.</param>
        /// <returns>The rating value after officer-specific modifiers.</returns>
        public int GetEffectiveRating(SkillRating rating)
        {
            int baseRating = GetBaseRating(rating);
            int bonus = GetTraitRatingBonus(rating, baseRating);
            switch (rating)
            {
                case SkillRating.Diplomacy:
                case SkillRating.Espionage:
                case SkillRating.Combat:
                    return CalculateForceRating(rating, bonus);
            }
            return checked(baseRating + bonus);
        }

        /// <summary>
        /// Combines active trait adjustments using the stored rating as the percentage basis.
        /// </summary>
        /// <param name="rating">The rating to adjust.</param>
        /// <param name="baseRating">The stored rating before temporary effects.</param>
        /// <returns>The combined point and percentage adjustment.</returns>
        private int GetTraitRatingBonus(SkillRating rating, int baseRating)
        {
            OfficerTraitStat stat = rating switch
            {
                SkillRating.Diplomacy => OfficerTraitStat.Diplomacy,
                SkillRating.Espionage => OfficerTraitStat.Espionage,
                SkillRating.Combat => OfficerTraitStat.Combat,
                SkillRating.Leadership => OfficerTraitStat.Leadership,
                SkillRating.ShipResearch => OfficerTraitStat.ShipResearch,
                SkillRating.TroopResearch => OfficerTraitStat.TroopResearch,
                SkillRating.FacilityResearch => OfficerTraitStat.FacilityResearch,
                _ => OfficerTraitStat.None,
            };
            TryGetTraitAdjustment(stat, baseRating, out int adjustment);
            return adjustment;
        }

        /// <summary>
        /// Combines matching active modifiers using the unmodified value as the percentage basis.
        /// </summary>
        /// <param name="stat">The value to adjust.</param>
        /// <param name="baseValue">The value before trait adjustments.</param>
        /// <param name="adjustment">The combined percentage and flat adjustment.</param>
        /// <param name="scope">The required recipient scope, or null to include every scope.</param>
        /// <returns>Whether any matching active modifier applies.</returns>
        private bool TryGetTraitAdjustment(
            OfficerTraitStat stat,
            int baseValue,
            out int adjustment,
            OfficerTraitModifierScope? scope = null
        )
        {
            bool applies = TryGetTraitModifiers(stat, scope, out int amount, out int percent);
            adjustment =
                stat == OfficerTraitStat.PersonnelTravelTime
                    ? checked(
                        IntegerMath.ScaleByPercent(baseValue, checked(100 + percent))
                        + amount
                        - baseValue
                    )
                    : checked(amount + IntegerMath.ScaleByPercent(baseValue, percent));
            return applies;
        }

        /// <summary>
        /// Returns the flat and relative modifiers that apply to this officer.
        /// </summary>
        /// <param name="stat">The value to adjust.</param>
        /// <returns>The combined flat amount and percentage.</returns>
        internal (int Amount, int Percent) GetTraitModifiers(OfficerTraitStat stat)
        {
            TryGetTraitModifiers(
                stat,
                OfficerTraitModifierScope.Self,
                out int amount,
                out int percent
            );
            return (amount, percent);
        }

        /// <summary>
        /// Returns the percentage points added to an officer's unmodified chance.
        /// </summary>
        /// <param name="stat">The chance being adjusted.</param>
        /// <param name="baseChance">The unmodified chance in percent.</param>
        /// <returns>The signed adjustment in percentage points.</returns>
        internal double GetTraitChanceAdjustment(OfficerTraitStat stat, double baseChance)
        {
            (int amount, int percent) = GetTraitModifiers(stat);
            return amount + baseChance * percent / _percentageScale;
        }

        /// <summary>
        /// Returns this officer's chance of evading capture when intercepted.
        /// </summary>
        /// <param name="baseChance">The unmodified evasion chance in percent.</param>
        /// <returns>The adjusted evasion chance in percent.</returns>
        internal double GetCaptureEvasionChance(int baseChance) =>
            Math.Clamp(
                baseChance
                    + GetTraitChanceAdjustment(OfficerTraitStat.CaptureEvasionChance, baseChance),
                0,
                100
            );

        /// <summary>
        /// Collects one stat's flat and percentage values from the officer's active traits.
        /// </summary>
        /// <param name="stat">The value being adjusted.</param>
        /// <param name="scope">The required recipient scope, or null for any scope.</param>
        /// <param name="amount">The combined flat adjustment.</param>
        /// <param name="percent">The combined relative adjustment.</param>
        /// <returns>Whether a matching modifier applies.</returns>
        private bool TryGetTraitModifiers(
            OfficerTraitStat stat,
            OfficerTraitModifierScope? scope,
            out int amount,
            out int percent
        )
        {
            amount = 0;
            percent = 0;
            if (stat == OfficerTraitStat.None)
                return false;

            bool applies = false;
            List<string> traits = Traits;
            if (traits != null)
            {
                for (int index = 0; index < traits.Count; index++)
                {
                    string traitID = traits[index];
                    if (
                        string.IsNullOrEmpty(traitID)
                        || ContainsEarlierTrait(traits, index, traitID)
                    )
                        continue;
                    applies |= AccumulateTraitAdjustment(
                        traitID,
                        stat,
                        scope,
                        ref amount,
                        ref percent
                    );
                }
            }
            List<OfficerTraitGrant> grants = TraitGrants;
            if (grants != null)
            {
                for (int index = 0; index < grants.Count; index++)
                {
                    OfficerTraitGrant grant = grants[index];
                    if (
                        grant == null
                        || string.IsNullOrEmpty(grant.TraitID)
                        || ContainsTrait(traits, grant.TraitID)
                        || ContainsEarlierGrant(grants, index, grant.TraitID)
                    )
                        continue;
                    applies |= AccumulateTraitAdjustment(
                        grant.TraitID,
                        stat,
                        scope,
                        ref amount,
                        ref percent
                    );
                }
            }
            return applies;
        }

        /// <summary>
        /// Adds one active trait's matching modifiers without searching unrelated definitions.
        /// </summary>
        /// <param name="traitID">The active trait identifier.</param>
        /// <param name="stat">The value being adjusted.</param>
        /// <param name="scope">The required recipient scope, or null to include every scope.</param>
        /// <param name="amount">The accumulated flat adjustment.</param>
        /// <param name="percent">The accumulated percentage adjustment.</param>
        /// <returns>Whether the trait supplied a matching modifier.</returns>
        private bool AccumulateTraitAdjustment(
            string traitID,
            OfficerTraitStat stat,
            OfficerTraitModifierScope? scope,
            ref int amount,
            ref int percent
        )
        {
            if (!_traitDefinitions.TryGetValue(traitID, out OfficerTraitDefinition definition))
                return false;

            bool applies = false;
            foreach (OfficerTraitModifier modifier in definition.Modifiers)
            {
                if (modifier.Stat != stat || scope.HasValue && modifier.Scope != scope.Value)
                    continue;
                applies = true;
                amount = checked(amount + (modifier.Amount ?? 0));
                percent = checked(percent + (modifier.Percent ?? 0));
            }
            return applies;
        }

        /// <summary>
        /// Returns whether an authored trait was already encountered in the active trait list.
        /// </summary>
        /// <param name="traits">The authored trait identifiers.</param>
        /// <param name="index">The exclusive end of the inspected range.</param>
        /// <param name="traitID">The identifier to find.</param>
        /// <returns>True when the identifier occurs before the specified index.</returns>
        private static bool ContainsEarlierTrait(List<string> traits, int index, string traitID)
        {
            for (int previous = 0; previous < index; previous++)
                if (string.Equals(traits[previous], traitID, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// Returns whether an authored trait list contains the specified identifier.
        /// </summary>
        /// <param name="traits">The authored trait identifiers, or null.</param>
        /// <param name="traitID">The identifier to find.</param>
        /// <returns>True when the trait is authored on the officer.</returns>
        private static bool ContainsTrait(List<string> traits, string traitID)
        {
            if (traits == null)
                return false;
            for (int index = 0; index < traits.Count; index++)
                if (string.Equals(traits[index], traitID, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// Returns whether a trait grant with the same identifier was already encountered.
        /// </summary>
        /// <param name="grants">The active trait grants.</param>
        /// <param name="index">The exclusive end of the inspected range.</param>
        /// <param name="traitID">The identifier to find.</param>
        /// <returns>True when an earlier grant already activates the trait.</returns>
        private static bool ContainsEarlierGrant(
            List<OfficerTraitGrant> grants,
            int index,
            string traitID
        )
        {
            for (int previous = 0; previous < index; previous++)
                if (
                    grants[previous] != null
                    && string.Equals(grants[previous].TraitID, traitID, StringComparison.Ordinal)
                )
                    return true;
            return false;
        }

        /// <summary>
        /// Returns whether the officer currently has a trait through either authorship or a grant.
        /// </summary>
        /// <param name="traitID">The trait identifier to find.</param>
        /// <returns>True when the trait is active; otherwise false.</returns>
        internal bool HasActiveTrait(string traitID)
        {
            List<string> traits = Traits;
            if (traits != null)
            {
                for (int index = 0; index < traits.Count; index++)
                {
                    if (string.Equals(traits[index], traitID, StringComparison.Ordinal))
                        return true;
                }
            }

            List<OfficerTraitGrant> grants = TraitGrants;
            if (grants != null)
            {
                for (int index = 0; index < grants.Count; index++)
                {
                    OfficerTraitGrant grant = grants[index];
                    if (
                        grant != null
                        && string.Equals(grant.TraitID, traitID, StringComparison.Ordinal)
                    )
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Resolves a validated trait definition or rejects an invalid runtime assignment.
        /// </summary>
        /// <param name="traitID">The trait identifier to resolve.</param>
        /// <returns>The resolved trait definition.</returns>
        private OfficerTraitDefinition RequireTraitDefinition(string traitID)
        {
            if (
                string.IsNullOrWhiteSpace(traitID)
                || !_traitDefinitions.TryGetValue(traitID, out OfficerTraitDefinition definition)
            )
            {
                throw new InvalidOperationException($"Unknown officer trait '{traitID}'.");
            }

            return definition;
        }

        /// <summary>
        /// Increments the officer's stored value for the specified rating.
        /// </summary>
        /// <param name="rating">The rating to increment.</param>
        /// <param name="amount">The amount to add.</param>
        public void IncrementBaseRating(SkillRating rating, int amount = 1)
        {
            SetBaseRating(rating, GetBaseRating(rating) + amount);
        }

        /// <summary>
        /// Returns the base research value for the given discipline.
        /// </summary>
        /// <param name="discipline">The research discipline to query.</param>
        /// <returns>The officer's base research value for that discipline.</returns>
        public int GetBaseRating(ResearchDiscipline discipline)
        {
            return GetBaseRating(GetRatingForResearchDiscipline(discipline));
        }

        /// <summary>
        /// Returns the research rating after applying active trait modifiers.
        /// </summary>
        /// <param name="discipline">The research discipline to query.</param>
        /// <returns>The officer's effective research rating for that discipline.</returns>
        public int GetEffectiveRating(ResearchDiscipline discipline)
        {
            return GetEffectiveRating(GetRatingForResearchDiscipline(discipline));
        }

        /// <summary>
        /// Adds the specified amount to the base research value for the given discipline.
        /// </summary>
        /// <param name="discipline">The research discipline to update.</param>
        /// <param name="amount">The amount to add.</param>
        public void IncrementBaseRating(ResearchDiscipline discipline, int amount = 1)
        {
            IncrementBaseRating(GetRatingForResearchDiscipline(discipline), amount);
        }

        /// <summary>
        /// Returns whether the officer is currently assigned to a mission.
        /// </summary>
        /// <returns>True if the officer's parent is a <see cref="Mission"/>; otherwise, false.</returns>
        public bool IsOnMission()
        {
            return GetParent() is Mission;
        }

        /// <summary>
        /// Attempts to place this officer in the custody of another faction.
        /// </summary>
        /// <param name="captorInstanceId">The instance ID of the capturing faction.</param>
        /// <param name="escapeInterval">The configured range between escape attempts.</param>
        /// <param name="currentTick">The capture tick.</param>
        /// <param name="random">The simulation random stream used to arm the escape timer.</param>
        /// <param name="canEscape">Whether the officer can attempt to escape captivity.</param>
        /// <returns>True when the officer was captured; otherwise false.</returns>
        internal bool TryCapture(
            string captorInstanceId,
            GameConfig.TickRangeConfig escapeInterval,
            int currentTick,
            IRandomNumberProvider random,
            bool canEscape = true
        )
        {
            if (((IMovable)this).GetTransitMovement() != null)
            {
                GameLogger.Warning(
                    $"Capture rejected: {GetDisplayName()} is in transit and cannot be captured."
                );
                return false;
            }

            bool captureStateChanged = !IsCaptured;
            IsCaptured = true;
            CaptorInstanceID = captorInstanceId;
            if (captureStateChanged && !CanEscape)
            {
                CanEscape = true;
                ScheduleEscapeAttempt(escapeInterval, random, currentTick);
            }
            bool escapeStateChanged = CanEscape != canEscape;
            CanEscape = canEscape;
            if (escapeStateChanged)
            {
                if (canEscape)
                    ScheduleEscapeAttempt(escapeInterval, random, currentTick);
                else
                    NextEscapeAttemptTick = 0;
            }
            return true;
        }

        /// <summary>
        /// Arms this officer's next escape attempt before subsequent operations consume randomness.
        /// Fixed intervals do not advance the simulation random stream.
        /// </summary>
        /// <param name="interval">The configured range between escape attempts.</param>
        /// <param name="random">The simulation random stream.</param>
        /// <param name="previousTick">The capture tick or the preceding attempt's due tick.</param>
        internal void ScheduleEscapeAttempt(
            GameConfig.TickRangeConfig interval,
            IRandomNumberProvider random,
            int previousTick
        )
        {
            int minimum = Math.Max(0, interval.Minimum);
            int maximum = Math.Max(minimum, interval.Maximum);
            int delay = maximum > minimum ? random.NextInt(minimum, maximum + 1) : minimum;
            NextEscapeAttemptTick = IsCaptured && CanEscape ? checked(previousTick + delay) : 0;
        }

        /// <summary>
        /// Clears custody and disables the escape timer when this officer is released.
        /// </summary>
        internal void ReleaseFromCaptivity()
        {
            IsCaptured = false;
            CaptorInstanceID = null;
            CanEscape = false;
            NextEscapeAttemptTick = 0;
        }

        /// <summary>
        /// Returns whether the injured officer is resting at a location controlled by their faction.
        /// </summary>
        /// <returns>True when the officer can recover injury points; otherwise, false.</returns>
        public bool CanHeal()
        {
            if (
                InjuryPoints <= 0
                || IsCaptured
                || IsKilled
                || IsOnMission()
                || ((IMovable)this).GetTransitMovement() != null
            )
                return false;

            string ownerInstanceID = GetOwnerInstanceID();
            if (string.IsNullOrEmpty(ownerInstanceID))
                return false;

            CapitalShip ship = GetParentOfType<CapitalShip>();
            if (ship?.GetOwnerInstanceID() == ownerInstanceID)
                return true;

            Fleet fleet = GetParentOfType<Fleet>();
            if (fleet?.GetOwnerInstanceID() == ownerInstanceID)
                return true;

            return GetParentOfType<Planet>()?.GetOwnerInstanceID() == ownerInstanceID;
        }

        /// <summary>
        /// Returns whether the current Force rank meets the configured fast-healing threshold.
        /// </summary>
        /// <returns>True when the current rank meets the configured threshold.</returns>
        public bool HealsFast()
        {
            GameConfig.JediConfig rules =
                _forceRules
                ?? throw new InvalidOperationException(
                    "Force rules are not configured for this officer."
                );
            return ForceRank >= rules.FastHealThreshold;
        }

        /// <summary>
        /// Returns whether the officer is a Jedi whose Force potential has not yet been revealed.
        /// </summary>
        /// <returns>True if this officer is an undiscovered Force user.</returns>
        public bool IsUndiscoveredForceUser()
        {
            return IsForceSensitive
                && !IsForceEligible
                && !IsCaptured
                && !IsKilled
                && !IsOnMission();
        }

        /// <summary>
        /// Rolls attributes once when an officer enters the campaign.
        /// </summary>
        /// <param name="rng">Campaign random number provider.</param>
        internal void RollStartingAttributes(IRandomNumberProvider rng)
        {
            AddRatingVariance(SkillRating.Diplomacy, DiplomacyVariance, rng);
            AddRatingVariance(SkillRating.Espionage, EspionageVariance, rng);
            AddRatingVariance(SkillRating.Combat, CombatVariance, rng);
            AddRatingVariance(SkillRating.Leadership, LeadershipVariance, rng);

            TryAdjustLoyalty(RollVariance(LoyaltyVariance, rng));
            ShipResearch += RollVariance(ShipResearchVariance, rng);
            TroopResearch += RollVariance(TroopResearchVariance, rng);
            FacilityResearch += RollVariance(FacilityResearchVariance, rng);

            if (IsKnownJedi)
            {
                IsForceSensitive = true;
                IsForceEligible = true;
                InitializeForceValue(rng);
            }
            else if (JediProbability > 0)
            {
                double jediProbability = JediProbability / 100.0;
                if (rng.NextDouble() < jediProbability)
                {
                    IsForceSensitive = true;
                    IsForceEligible = false;
                    ForceValue = 0;
                }
            }
        }

        /// <summary>
        /// Adds an inclusive variance roll to the officer's existing rating.
        /// </summary>
        /// <param name="rating">The rating to add variance to.</param>
        /// <param name="variance">The signed extent of the random variance.</param>
        /// <param name="rng">Random number provider.</param>
        private void AddRatingVariance(SkillRating rating, int variance, IRandomNumberProvider rng)
        {
            SetBaseRating(rating, GetBaseRating(rating) + RollVariance(variance, rng));
        }

        /// <summary>
        /// Returns a variance roll that includes both zero and the configured extent.
        /// </summary>
        /// <param name="variance">Signed extent of the roll.</param>
        /// <param name="rng">Random number provider.</param>
        /// <returns>A value from zero through a positive extent, or from a negative extent through zero.</returns>
        private static int RollVariance(int variance, IRandomNumberProvider rng)
        {
            return variance >= 0 ? rng.NextInt(0, checked(variance + 1)) : rng.NextInt(variance, 1);
        }

        /// <summary>
        /// Initializes a revealed Force rating only while its stored experience is zero.
        /// </summary>
        /// <param name="provider">The random number provider used for the inclusive template variance.</param>
        internal void InitializeForceValue(IRandomNumberProvider provider)
        {
            if (ForceValue == 0 && IsForceSensitive && IsForceEligible)
            {
                int upperBound = unchecked(
                    JediLevelVariance < 0 ? 1 - JediLevelVariance : JediLevelVariance + 1
                );
                int variance = upperBound > 1 ? provider.NextInt(0, upperBound) : 0;
                ForceValue = JediLevel + (JediLevelVariance < 0 ? -variance : variance);
            }
        }

        /// <summary>
        /// Adds the specified amount to injury points, clamped to [0, maxInjury].
        /// </summary>
        /// <param name="amount">The amount of injury to apply.</param>
        /// <param name="maxInjury">Upper bound for injury points.</param>
        public void ApplyInjury(int amount, int maxInjury)
        {
            if (InjuryPoints == 0)
                _healingProgress = null;
            InjuryPoints = Math.Min(maxInjury, Math.Max(0, InjuryPoints + amount));
        }

        /// <summary>
        /// Applies a day of natural healing and retains any fractional injury point.
        /// </summary>
        /// <param name="baseAmount">The configured injury points recovered per day.</param>
        internal void RecoverInjury(int baseAmount)
        {
            (int amount, int percent) = GetTraitModifiers(OfficerTraitStat.HealingRate);
            long rate = Math.Max(
                0L,
                baseAmount * ((long)_percentageScale + percent) + (long)amount * _percentageScale
            );
            long progress = rate + (_healingProgress ?? 0);
            int remainder = (int)(progress % _percentageScale);
            _healingProgress = remainder == 0 ? null : remainder;
            Heal((int)Math.Min(InjuryPoints, progress / _percentageScale));
        }

        /// <summary>
        /// Subtracts the specified amount from injury points, floored at zero.
        /// </summary>
        /// <param name="amount">The amount to heal.</param>
        public void Heal(int amount)
        {
            InjuryPoints = Math.Max(0, InjuryPoints - amount);
            if (InjuryPoints == 0)
                _healingProgress = null;
        }

        /// <summary>
        /// Maps a research discipline to the officer rating that stores its base value.
        /// </summary>
        /// <param name="discipline">The research discipline to map.</param>
        /// <returns>The corresponding officer rating, or <see cref="SkillRating.None"/>.</returns>
        public static SkillRating GetRatingForResearchDiscipline(ResearchDiscipline discipline)
        {
            return discipline switch
            {
                ResearchDiscipline.ShipDesign => SkillRating.ShipResearch,
                ResearchDiscipline.FacilityDesign => SkillRating.FacilityResearch,
                ResearchDiscipline.TroopTraining => SkillRating.TroopResearch,
                _ => SkillRating.None,
            };
        }

        /// <summary>
        /// Returns a rating value after applying this officer's Force bonus.
        /// </summary>
        /// <param name="baseRating">The stored rating value.</param>
        /// <returns>The Force-adjusted rating value.</returns>
        private int ApplyForceRatingBonus(int baseRating)
        {
            return baseRating + (baseRating * ForceRank) / _percentageScale;
        }

        /// <summary>
        /// Calculates the current signed rating after Force and injury modifiers.
        /// </summary>
        /// <param name="rating">The diplomacy, espionage, or combat rating to calculate.</param>
        /// <param name="traitBonus">The trait adjustment calculated from the stored rating.</param>
        /// <returns>The signed sixteen-bit rating after Force, traits, and injury.</returns>
        private int CalculateForceRating(SkillRating rating, int traitBonus)
        {
            int enhanced = checked(ApplyForceRatingBonus(GetBaseRating(rating)) + traitBonus);
            if (rating == SkillRating.Combat)
                enhanced = Math.Max(0, enhanced - InjuryPoints);
            return unchecked((short)enhanced);
        }

        /// <summary>
        /// Returns whether the officer can be ordered to move.
        /// </summary>
        /// <returns>True if the officer can receive a normal movement order.</returns>
        public bool IsMovable()
        {
            if (PendingEvacuationPlanetInstanceID != null || GetParent() is OffMapLocation)
                return false;
            if (GetParent() is Mission mission)
                return mission.IsComplete() && Movement == null;
            return Movement == null;
        }

        /// <summary>
        /// Selects one available voice path for an officer event.
        /// </summary>
        /// <param name="voiceLineType">The officer event requesting a voice response.</param>
        /// <param name="provider">The random source used when multiple paths are available.</param>
        /// <returns>The selected path, or null when no matching voice exists.</returns>
        public string GetVoicePath(
            OfficerVoiceLineType voiceLineType,
            IRandomNumberProvider provider
        )
        {
            return SelectVoicePath(VoiceSet.GetPaths(voiceLineType), provider);
        }

        /// <summary>
        /// Reports whether an officer event has at least one available voice path.
        /// </summary>
        /// <param name="voiceLineType">The officer event to inspect.</param>
        /// <returns>True when a matching voice path exists.</returns>
        public bool HasVoicePath(OfficerVoiceLineType voiceLineType)
        {
            IReadOnlyList<string> paths = VoiceSet.GetPaths(voiceLineType);
            return paths?.Count > 0;
        }

        /// <summary>
        /// Selects one path from an available voice collection.
        /// </summary>
        /// <param name="paths">The available voice paths.</param>
        /// <param name="provider">The optional random source.</param>
        /// <returns>The selected path, or null when the collection is empty.</returns>
        private static string SelectVoicePath(
            IReadOnlyList<string> paths,
            IRandomNumberProvider provider
        )
        {
            if (paths == null || paths.Count == 0)
                return null;

            if (paths.Count == 1 || provider == null)
                return paths[0];

            return paths[provider.NextInt(0, paths.Count)];
        }
    }
}
