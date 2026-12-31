using System;
using Rebellion.Util.Serialization;

namespace Rebellion.Game
{
    /// <summary>
    /// Metadata about the game (e.g. save game name, player id, etc).
    /// </summary>
    [PersistableObject]
    public sealed class GameMetadata
    {
        public const int CurrentSaveVersion = 2;

        [PersistableMember(Name = nameof(CampaignID))]
        private string _campaignId;

        [PersistableMember(Name = nameof(MultiplayerCampaign))]
        private MultiplayerCampaignIdentity _multiplayerCampaign;

        [PersistableMember(Name = nameof(SaveID))]
        [PersistableReadAlias("SharedSaveToken")]
        private string _saveId;

        [PersistableMember(Name = nameof(SaveDisplayName))]
        private string _saveDisplayName;

        [PersistableMember(Name = nameof(PlayerFactionID))]
        private string _playerFactionId;

        [PersistableMember(Name = nameof(Difficulty))]
        private GameDifficulty? _difficulty;

        [PersistableMember(Name = nameof(IsCustomGame))]
        private bool _isCustomGame;

        [PersistableMember(Name = nameof(CurrentTick))]
        private int? _currentTick;

        [PersistableMember(Name = nameof(PackID))]
        private string _packId;

        [PersistableMember(Name = nameof(PackVersion))]
        private string _packVersion;

        [PersistableMember(Name = nameof(ScenarioID))]
        private string _scenarioId;

        [PersistableMember(Name = nameof(ModIDs))]
        private string[] _modIds = Array.Empty<string>();

        [PersistableMember(Name = nameof(ModVersions))]
        private string[] _modVersions = Array.Empty<string>();

        [PersistableMember(Name = nameof(ModProjectFolders))]
        private string[] _modProjectFolders = Array.Empty<string>();

        [PersistableMember(Name = nameof(ModCodeHashes))]
        private string[] _modCodeHashes = Array.Empty<string>();

        [PersistableMember(Name = nameof(OpeningBriefingCompleted))]
        private bool _openingBriefingCompleted;

        [PersistableMember(Name = nameof(LastSavedUtc))]
        private DateTime _lastSavedUtc;

        [PersistableMember(Name = nameof(SaveVersion))]
        private int _saveVersion;

        /// <summary>
        /// Gets or sets the admitted account and faction bindings, or null for a single-player save.
        /// </summary>
        [PersistableIgnore]
        public MultiplayerCampaignIdentity MultiplayerCampaign
        {
            get => _multiplayerCampaign;
            set => _multiplayerCampaign = value;
        }

        /// <summary>
        /// Gets or sets the identity shared by both participant copies of one save.
        /// </summary>
        [PersistableIgnore]
        public string SaveID
        {
            get => _saveId;
            set => _saveId = value;
        }

        /// <summary>
        /// Gets whether this save belongs to an authenticated multiplayer campaign.
        /// </summary>
        [PersistableIgnore]
        public bool IsMultiplayer => _multiplayerCampaign != null;

        /// <summary>
        /// Gets or sets the persistent identity shared by this campaign's save history.
        /// </summary>
        [PersistableIgnore]
        public string CampaignID
        {
            get => _campaignId;
            set => _campaignId = value;
        }

        [PersistableIgnore]
        public string SaveDisplayName
        {
            get => _saveDisplayName;
            set => _saveDisplayName = value;
        }

        [PersistableIgnore]
        public string PlayerFactionID
        {
            get => _playerFactionId;
            set => _playerFactionId = value;
        }

        [PersistableIgnore]
        public GameDifficulty? Difficulty
        {
            get => _difficulty;
            set => _difficulty = value;
        }

        [PersistableIgnore]
        public bool IsCustomGame
        {
            get => _isCustomGame;
            set => _isCustomGame = value;
        }

        [PersistableIgnore]
        public int? CurrentTick
        {
            get => _currentTick;
            set => _currentTick = value;
        }

        [PersistableIgnore]
        public string PackID
        {
            get => _packId;
            set => _packId = value;
        }

        [PersistableIgnore]
        public string PackVersion
        {
            get => _packVersion;
            set => _packVersion = value;
        }

        [PersistableIgnore]
        public string ScenarioID
        {
            get => _scenarioId;
            set => _scenarioId = value;
        }

        [PersistableIgnore]
        public string[] ModIDs
        {
            get => _modIds;
            set => _modIds = value;
        }

        [PersistableIgnore]
        public string[] ModVersions
        {
            get => _modVersions;
            set => _modVersions = value;
        }

        /// <summary>
        /// Identifies working copies alongside exact versions. Older saves contain only installed mods.
        /// </summary>
        [PersistableIgnore]
        public string[] ModProjectFolders
        {
            get => _modProjectFolders ?? Array.Empty<string>();
            set => _modProjectFolders = value;
        }

        /// <summary>
        /// SHA-256 of each gameplay mod's DLL in load order. XML layers have empty entries.
        /// The entire array is empty when no layer supplies code.
        /// </summary>
        [PersistableIgnore]
        public string[] ModCodeHashes
        {
            get => _modCodeHashes;
            set => _modCodeHashes = value ?? Array.Empty<string>();
        }

        [PersistableIgnore]
        public bool OpeningBriefingCompleted
        {
            get => _openingBriefingCompleted;
            set => _openingBriefingCompleted = value;
        }

        [PersistableIgnore]
        public DateTime LastSavedUtc
        {
            get => _lastSavedUtc;
            set => _lastSavedUtc = value;
        }

        [PersistableIgnore]
        public int SaveVersion
        {
            get => _saveVersion;
            set => _saveVersion = value;
        }
    }
}
