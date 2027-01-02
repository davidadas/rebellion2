using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Game
{
    /// <summary>
    /// Specifies different speeds for the game tick processing.
    /// </summary>
    public enum TickSpeed
    {
        Fast,
        Medium,
        Slow,
        Paused,
        VerySlow,
    }

    /// <summary>
    /// Represents the root node of the game scene graph. The game root owns global state
    /// such as factions, events, configuration, random state, and the node registry used
    /// by systems to process the simulation.
    /// </summary>
    [PersistableObject(Name = "Game")]
    public class GameRoot : IModDataOwner
    {
        [PersistableMember(Name = "ModData")]
        private SortedDictionary<string, string> _modData;

        SortedDictionary<string, string> IModDataOwner.ModData
        {
            get => _modData;
            set => _modData = value;
        }

        // Scene graph.
        private GalaxyMap _galaxy;
        private List<OffMapLocation> _offMapLocations = new();

        /// <summary>
        /// Gets the off-map roots whose traveling occupants must advance with the campaign.
        /// </summary>
        [PersistableIgnore]
        internal IReadOnlyList<OffMapLocation> OffMapLocations => _offMapLocations;

        // Game details.
        [PersistableMember(Name = nameof(Summary))]
        private GameSummary _summary = new GameSummary();

        [PersistableMember(Name = nameof(Metadata))]
        private GameMetadata _metadata = new GameMetadata();

        [PersistableMember(Name = nameof(CampaignStatistics))]
        private CampaignStatistics _campaignStatistics;

        /// <summary>
        /// Gets the saved lifetime counters for this campaign.
        /// </summary>
        [PersistableIgnore]
        public CampaignStatistics CampaignStatistics =>
            _campaignStatistics ??= new CampaignStatistics();

        [PersistableIgnore]
        public GameSummary Summary
        {
            get => _summary;
            set => _summary = value;
        }

        [PersistableIgnore]
        public GameMetadata Metadata
        {
            get => _metadata;
            set => _metadata = value;
        }

        // Configuration.
        [PersistableIgnore]
        public GameConfig Config { get; private set; }

        /// <summary>
        /// Gets or sets the faction presented as local on this machine. This runtime-only value is
        /// intentionally excluded from shared saves and network snapshots.
        /// </summary>
        [PersistableIgnore]
        public string LocalPlayerFactionID { get; set; }

        // Random generators.
        [PersistableIgnore]
        private IRandomNumberProvider _random;

        /// <summary>
        /// Gets or replaces the gameplay random stream, retaining its seed in the saved summary.
        /// </summary>
        [PersistableIgnore]
        public IRandomNumberProvider Random
        {
            get => _random ??= new SystemRandomProvider(Summary.Seed, _restoredIndex);
            set
            {
                _random = value;
                if (value is SystemRandomProvider seeded)
                    Summary.Seed = seeded.Seed;
            }
        }

        [PersistableIgnore]
        private long _restoredIndex;

        [PersistableMember(Name = nameof(RandomIndex))]
        private long PersistedRandomIndex
        {
            get => (_random as SystemRandomProvider)?.CallCount ?? _restoredIndex;
            set
            {
                _restoredIndex = value;
                if (_random is SystemRandomProvider srp && srp.CallCount != value)
                    _random = new SystemRandomProvider(Summary.Seed, value);
            }
        }

        [PersistableIgnore]
        public long RandomIndex
        {
            get => PersistedRandomIndex;
            set => PersistedRandomIndex = value;
        }

        [PersistableMember(Name = nameof(IDCounter))]
        [PersistableReadAlias("RuntimeIdentifierIndex")]
        private long _idCounter;

        /// <summary>
        /// Gets or sets whether this runtime uses the game's persisted identity sequence.
        /// Multiplayer admission enables the sequence before accepting gameplay operations.
        /// </summary>
        [PersistableIgnore]
        public bool UseDeterministicRuntimeIdentifiers { get; set; }

        /// <summary>
        /// Gets the number of IDs allocated from this game's deterministic sequence.
        /// </summary>
        [PersistableIgnore]
        public long IDCounter => _idCounter;

        // Game state.
        [PersistableMember(Name = nameof(CurrentTick))]
        private int _currentTick;

        [PersistableMember(Name = nameof(GameSpeed))]
        private TickSpeed _gameSpeed = TickSpeed.Slow;

        [PersistableIgnore]
        public int CurrentTick
        {
            get => _currentTick;
            set => _currentTick = value;
        }

        [PersistableIgnore]
        public TickSpeed GameSpeed
        {
            get => _gameSpeed;
            set => _gameSpeed = value;
        }

        private ActiveBattle _activeBattle;

        /// <summary>
        /// Gets the independently persisted battle currently in progress.
        /// </summary>
        public ActiveBattle ActiveBattle
        {
            get => _activeBattle;
            set
            {
                value?.ValidateResumeState();
                _activeBattle = value;
            }
        }

        // Game events.
        [PersistableMember(Name = "EventPool")]
        private List<GameEvent> _eventPool = new List<GameEvent>();

        [PersistableMember(Name = nameof(EventRuntime))]
        private GameEventRuntimeState _eventRuntime = new GameEventRuntimeState();

        [PersistableIgnore]
        public GameEventRuntimeState EventRuntime
        {
            get => _eventRuntime;
            set => _eventRuntime = value;
        }

        // Scene nodes.
        [PersistableIgnore]
        public Dictionary<string, ISceneNode> NodesByInstanceID =
            new Dictionary<string, ISceneNode>();

        [PersistableIgnore]
        private readonly List<Officer> _registeredOfficers = new List<Officer>();

        /// <summary>
        /// Gets the registered officer roster, including disabled officers, without traversing the scene.
        /// Callers must finish enumeration before adding or removing registered officers.
        /// </summary>
        [PersistableIgnore]
        internal IReadOnlyList<Officer> RegisteredOfficers => _registeredOfficers;

        // Game objects.
        [PersistableMember(Name = "Factions")]
        private List<Faction> _factions = new List<Faction>();

        [PersistableMember(Name = "Players")]
        private List<Player> _players = new List<Player>();

        [PersistableMember(Name = "UnrecruitedOfficers")]
        private List<Officer> _unrecruitedOfficers = new List<Officer>();

        /// <summary>
        /// Gets or restores the campaign map and refreshes its scene registration.
        /// </summary>
        [PersistableMember(Name = nameof(Galaxy))]
        private GalaxyMap PersistedGalaxy
        {
            get => _galaxy;
            set
            {
                if (value != null)
                {
                    _galaxy = value;
                    RebuildSceneState();
                }
            }
        }

        /// <summary>
        /// Gets or restores off-map scene roots and their occupants.
        /// </summary>
        [PersistableMember(Name = "OffMapLocations")]
        private List<OffMapLocation> PersistedOffMapLocations
        {
            get => _offMapLocations.Count == 0 ? null : _offMapLocations;
            set
            {
                _offMapLocations = value ?? new();
                RebuildSceneState();
            }
        }

        [PersistableIgnore]
        public GalaxyMap Galaxy
        {
            get => _galaxy;
            set => PersistedGalaxy = value;
        }

        /// <summary>
        /// Default constructor used for deserialization.
        /// </summary>
        public GameRoot()
        {
            Galaxy = new GalaxyMap();
        }

        /// <summary>
        /// Creates an identity from the enabled per-game sequence or the normal random identity source.
        /// </summary>
        /// <returns>A unique 32-digit hexadecimal identity within this game's runtime sequence.</returns>
        public string GenerateRuntimeIdentifier()
        {
            if (!UseDeterministicRuntimeIdentifiers)
                return Guid.NewGuid().ToString("N");

            ulong seed = MixRuntimeIdentifier(unchecked((uint)Summary.Seed + 0x9e3779b97f4a7c15UL));
            ulong position = MixRuntimeIdentifier((ulong)checked(++_idCounter));
            return new Guid(
                unchecked((int)(seed >> 32)),
                unchecked((short)(seed >> 16)),
                unchecked((short)seed),
                (byte)(position >> 56),
                (byte)(position >> 48),
                (byte)(position >> 40),
                (byte)(position >> 32),
                (byte)(position >> 24),
                (byte)(position >> 16),
                (byte)(position >> 8),
                (byte)position
            ).ToString("N");
        }

        /// <summary>
        /// Assigns an accepted entity's missing identity when per-game deterministic identities are enabled.
        /// Existing identities and the normal lazy identity source are preserved.
        /// </summary>
        /// <param name="entity">The runtime entity being attached or delivered.</param>
        internal void EnsureRuntimeIdentifier(BaseGameEntity entity)
        {
            if (UseDeterministicRuntimeIdentifiers && string.IsNullOrEmpty(entity.PeekInstanceID()))
                entity.InstanceID = GenerateRuntimeIdentifier();
        }

        /// <summary>
        /// Applies a fixed, reversible integer mixing operation to one identity component.
        /// </summary>
        /// <param name="value">The seed or sequence component.</param>
        /// <returns>The mixed 64-bit component.</returns>
        private static ulong MixRuntimeIdentifier(ulong value)
        {
            unchecked
            {
                value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
                value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
                return value ^ (value >> 31);
            }
        }

        /// <summary>
        /// Injects runtime configuration.
        /// </summary>
        /// <param name="config">The configuration to inject.</param>
        public void SetConfig(GameConfig config)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));

            Config = config;
            foreach (Officer officer in _registeredOfficers)
                officer.BindForceRules(config.Jedi);
        }

        /// <summary>
        /// Gets the game configuration.
        /// Throws if config not set (caller forgot to inject).
        /// </summary>
        /// <returns>The game configuration.</returns>
        public GameConfig GetConfig()
        {
            if (Config == null)
            {
                throw new InvalidOperationException(
                    "GameConfig not set. Call Game.SetConfig() during initialization."
                );
            }

            return Config;
        }

        /// <summary>
        /// Returns the runtime difficulty modifier for a faction.
        /// </summary>
        /// <param name="faction">The faction whose modifier is requested.</param>
        /// <returns>The launch override, configured AI modifier, or a neutral modifier.</returns>
        public DifficultyModifiers GetDifficultyModifier(Faction faction)
        {
            if (faction == null)
                return new DifficultyModifiers();

            if (IsFactionAIControlled(faction))
            {
                if (Summary?.CustomSettings?.AIDifficultyModifiers != null)
                    return Summary.CustomSettings.AIDifficultyModifiers;

                if (
                    Summary != null
                    && Config?.DifficultyModifiers != null
                    && Config.DifficultyModifiers.TryGetValue(
                        Summary.Difficulty,
                        out DifficultyModifiers modifier
                    )
                )
                {
                    return modifier;
                }

                return new DifficultyModifiers();
            }

            if (
                Summary?.CustomSettings?.PlayerDifficultyModifiers != null
                && faction.InstanceID == Summary.PlayerFactionID
            )
                return Summary.CustomSettings.PlayerDifficultyModifiers;

            return new DifficultyModifiers();
        }

        /// <summary>
        /// Returns the runtime difficulty modifier for an owning faction identifier.
        /// </summary>
        /// <param name="ownerInstanceId">The owning faction identifier.</param>
        /// <returns>The launch override, configured AI modifier, or a neutral modifier.</returns>
        public DifficultyModifiers GetDifficultyModifier(string ownerInstanceId)
        {
            List<Faction> factions = _factions;
            for (int index = 0; index < factions.Count; index++)
            {
                Faction faction = factions[index];
                if (faction.InstanceID == ownerInstanceId)
                    return GetDifficultyModifier(faction);
            }

            return GetDifficultyModifier((Faction)null);
        }

        /// <summary>
        /// Sets the game speed for tick processing.
        /// Affects how quickly the game state updates and events are processed.
        /// </summary>
        /// <param name="gameSpeed">The desired game speed.</param>
        public void SetGameSpeed(TickSpeed gameSpeed)
        {
            GameSpeed = gameSpeed;
        }

        /// <summary>
        /// Gets the current game speed.
        /// Used by GameManager to determine how quickly to process game ticks and events.
        /// Affects the pacing of the game and how quickly the game state updates.
        /// For example, Fast speed may process multiple ticks per second, while Slow may process one tick every few seconds.
        /// Paused means no ticks are processed until the speed is changed.
        /// The actual tick processing logic in GameManager should reference this value to adjust its timing accordingly.
        /// </summary>
        /// <returns>The current game speed.</returns>
        public TickSpeed GetGameSpeed()
        {
            return GameSpeed;
        }

        /// <summary>
        /// Returns the factions in the game.
        /// </summary>
        /// <returns>A list of factions in the game.</returns>
        public List<Faction> GetFactions()
        {
            return _factions;
        }

        /// <summary>
        /// Returns the participants in this game.
        /// </summary>
        /// <returns>The game participants.</returns>
        public List<Player> GetPlayers()
        {
            return _players;
        }

        /// <summary>
        /// Returns the participant controlling the selected faction.
        /// </summary>
        /// <param name="factionInstanceID">The controlled faction identifier.</param>
        /// <returns>The controlling participant, or null when none is assigned.</returns>
        public Player GetFactionPlayer(string factionInstanceID)
        {
            List<Player> players = _players;
            if (players == null)
                throw new ArgumentNullException("source");
            for (int index = 0; index < players.Count; index++)
            {
                Player player = players[index];
                if (player.FactionID == factionInstanceID)
                    return player;
            }

            return null;
        }

        /// <summary>
        /// Assigns a controller to a faction in this game.
        /// </summary>
        /// <param name="factionInstanceID">The faction being controlled.</param>
        /// <param name="playerID">The participant identifier.</param>
        /// <param name="controllerType">The kind of controller assigned to the participant.</param>
        public void SetFactionController(
            string factionInstanceID,
            string playerID,
            PlayerControllerType controllerType
        )
        {
            Player player = _players.FirstOrDefault(candidate =>
                candidate.FactionID == factionInstanceID
            );
            if (player == null)
            {
                player = new Player { FactionID = factionInstanceID };
                _players.Add(player);
            }

            player.PlayerID = playerID;
            player.ControllerType = controllerType;
        }

        /// <summary>
        /// Returns whether a faction has no human participant controlling it.
        /// </summary>
        /// <param name="faction">The faction to inspect.</param>
        /// <returns>True when the faction is AI controlled.</returns>
        public bool IsFactionAIControlled(Faction faction)
        {
            if (faction == null)
                throw new ArgumentNullException(nameof(faction));

            return GetFactionPlayer(faction.InstanceID)?.ControllerType
                != PlayerControllerType.Human;
        }

        /// <summary>
        /// Returns the faction controlled by the local human player.
        /// </summary>
        /// <returns>The player's <see cref="Faction"/>.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no human participant is configured or its faction does not exist.
        /// </exception>
        public Faction GetPlayerFaction()
        {
            string factionInstanceID = !string.IsNullOrWhiteSpace(LocalPlayerFactionID)
                ? LocalPlayerFactionID
                : _players
                    .FirstOrDefault(player => player.ControllerType == PlayerControllerType.Human)
                    ?.FactionID;
            if (string.IsNullOrEmpty(factionInstanceID))
                throw new InvalidOperationException("No human player faction is configured.");

            Faction faction = _factions.FirstOrDefault(f => f.InstanceID == factionInstanceID);

            if (faction == null)
            {
                throw new InvalidOperationException(
                    $"Player faction with InstanceID '{factionInstanceID}' does not exist in this game."
                );
            }

            return faction;
        }

        /// <summary>
        /// Returns the faction with the specified ID.
        /// </summary>
        /// <param name="ownerInstanceId">The ID of the faction to retrieve.</param>
        /// <returns>The faction with the specified ID.</returns>
        public Faction GetFactionByOwnerInstanceID(string ownerInstanceId)
        {
            List<Faction> factions = GetFactions();
            for (int index = 0; index < factions.Count; index++)
            {
                Faction faction = factions[index];
                if (faction.InstanceID == ownerInstanceId)
                    return faction;
            }

            throw new SceneNodeNotFoundException(ownerInstanceId);
        }

        /// <summary>
        /// Returns the root of the campaign map.
        /// </summary>
        /// <returns>The galaxy map.</returns>
        public GalaxyMap GetGalaxyMap()
        {
            return Galaxy;
        }

        /// <summary>
        /// Registers a new location outside the campaign map under an authored identifier.
        /// </summary>
        /// <param name="instanceID">The unique scene-node identifier.</param>
        /// <param name="displayName">The name shown for the location.</param>
        /// <returns>The newly registered location, or null if it already exists.</returns>
        internal OffMapLocation CreateOffMapLocation(string instanceID, string displayName)
        {
            if (string.IsNullOrWhiteSpace(instanceID) || string.IsNullOrWhiteSpace(displayName))
                throw new InvalidOperationException(
                    "CreateOffMapLocation requires an InstanceID and a DisplayName."
                );
            if (
                GetSceneNodeByInstanceID<OffMapLocation>(instanceID, includeDisabled: true)
                    is { } existing
                && existing.DisplayName == displayName
            )
                return null;

            OffMapLocation location = new OffMapLocation
            {
                InstanceID = instanceID,
                DisplayName = displayName,
            };
            AddSceneNodeByInstanceID(location);
            _offMapLocations.Add(location);
            return location;
        }

        /// <summary>
        /// Reuses the faction's prison when it has no ship or planet to hold an officer.
        /// </summary>
        /// <param name="captor">The faction responsible for the prisoners.</param>
        /// <returns>The registered off-map prison for this faction.</returns>
        internal OffMapLocation GetOrCreatePrison(Faction captor)
        {
            foreach (OffMapLocation location in _offMapLocations)
                if (location.IsPrison && location.OwnerInstanceID == captor.InstanceID)
                    return location;

            OffMapLocation prison = CreateOffMapLocation(
                GenerateRuntimeIdentifier(),
                $"{captor.GetDisplayName() ?? captor.InstanceID} prison"
            );
            prison.OwnerInstanceID = captor.InstanceID;
            prison.IsPrison = true;
            return prison;
        }

        /// <summary>
        /// Deregisters an empty off-map location created while preparing an event.
        /// </summary>
        /// <param name="location">The location to remove.</param>
        internal void RemoveEmptyOffMapLocation(OffMapLocation location)
        {
            if (location.GetChildren(includeDisabled: true).Count != 0)
                throw new InvalidOperationException("Cannot remove an occupied off-map location.");
            if (_offMapLocations.Remove(location))
                RemoveSceneNodeByInstanceID(location);
        }

        /// <summary>
        /// Removes a subtree from containment, faction ownership indexes, and
        /// the global instance registry so it can no longer participate in gameplay.
        /// </summary>
        /// <param name="node">The subtree root to delete.</param>
        public void DeleteNode(ISceneNode node)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            if (node.GetParent() == null)
                throw new InvalidOperationException(
                    $"Cannot delete '{node.GetDisplayName()}' because it has no parent."
                );
            node.GetParent().RemoveChild(node);
            node.SetParent(null);
            foreach (ISceneNode child in ((BaseSceneNode)node).EnumerateSubtreeIncludingDisabled())
            {
                DeregsiterOwnedUnit(child);
                RemoveSceneNodeByInstanceID(child);
            }
        }

        /// <summary>
        /// Updates a node's local active state.
        /// </summary>
        /// <param name="node">The node whose local active state changes.</param>
        /// <param name="enabled">Whether the node should be locally active.</param>
        internal void SetNodeEnabled(ISceneNode node, bool enabled)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            if (node.IsEnabled == enabled)
                return;
            node.IsEnabled = enabled;
        }

        /// <summary>
        /// Transfers or releases a registered node between faction ownership indexes without
        /// changing its parent, descendants, retained state, or remembered parent.
        /// </summary>
        /// <param name="node">The node whose owner changes.</param>
        /// <param name="ownerInstanceId">
        /// The receiving faction's stable instance ID, or null to release faction ownership.
        /// </param>
        public void ChangeOwnership(ISceneNode node, string ownerInstanceId)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));

            if (ownerInstanceId != null)
                GetFactionByOwnerInstanceID(ownerInstanceId);

            DeregsiterOwnedUnit(node);
            node.SetOwnerInstanceID(ownerInstanceId);
            RegisterOwnedUnit(node);
        }

        /// <summary>
        /// Releases a destroyed planet's control and clears its population-dependent activity.
        /// Surviving units keep their owners and locations.
        /// </summary>
        /// <param name="planet">The destroyed planet whose active control state is cleared.</param>
        internal void NeutralizeDestroyedPlanet(Planet planet)
        {
            if (planet?.IsDestroyed != true)
                return;

            Faction previousOwner = string.IsNullOrEmpty(planet.OwnerInstanceID)
                ? null
                : GetFactionByOwnerInstanceID(planet.OwnerInstanceID);
            if (previousOwner?.HQInstanceID == planet.InstanceID)
                previousOwner.HQInstanceID = null;

            DeregsiterOwnedUnit(planet);
            planet.ClearDestroyedControl();
        }

        /// <summary>
        /// Attaches a node to a parent node.
        /// </summary>
        /// <param name="node">The node to attach.</param>
        /// <param name="parent">The parent node to attach the node to.</param>
        /// <exception cref="SceneAccessException">Thrown when the node is not allowed to be attached.</exception>
        public void AttachNode(ISceneNode node, ISceneNode parent)
        {
            // If the node already has a parent, throw an exception.
            if (node.GetParent() != null)
            {
                throw new InvalidOperationException(
                    $"Cannot attach node \"{node.GetDisplayName()}\" to parent \"{parent.GetDisplayName()}\" because it already has a parent."
                );
            }

            EnsureRuntimeIdentifier((BaseGameEntity)node);
            parent.AddChild(node);
            RegisterAttachment(node, parent);
        }

        /// <summary>
        /// Restores an embarked survivor at the wreck for capture or escape before onward travel.
        /// </summary>
        /// <param name="officer">The officer still attached to the lost ship.</param>
        /// <param name="origin">The system where the ship was destroyed.</param>
        internal void RestoreShipSurvivor(Officer officer, Planet origin)
        {
            if (officer.GetParent() is not CapitalShip)
                throw new InvalidOperationException("Ship recovery requires an embarked officer.");

            DetachNode(officer);
            origin.AddShipSurvivor(officer);
            RegisterAttachment(officer, origin);
        }

        /// <summary>
        /// Links an accepted child to its parent and registers the subtree.
        /// </summary>
        /// <param name="node">The accepted child.</param>
        /// <param name="parent">The container that accepted the child.</param>
        private void RegisterAttachment(ISceneNode node, ISceneNode parent)
        {
            node.SetParent(parent);

            // Register the node to the faction's list of owned units.
            RegisterOwnedUnit(node);

            // Register the node and its children.
            foreach (ISceneNode child in ((BaseSceneNode)node).EnumerateSubtreeIncludingDisabled())
                AddSceneNodeByInstanceID(child);
        }

        /// <summary>
        /// Detaches a node from its parent.
        /// </summary>
        /// <param name="node">The node to detach.</param>
        /// <exception cref="SceneAccessException">Thrown when the node is not allowed to be detached.</exception>
        public void DetachNode(ISceneNode node)
        {
            if (node.GetParent() == null)
            {
                throw new InvalidOperationException(
                    $"Cannot detach node \"{node.GetDisplayName()}\" because it does not have a parent."
                );
            }

            ISceneNode parent = node.GetParent();

            parent.RemoveChild(node);
            node.SetParent(null);

            // Deregister the node from the faction's list of owned units.
            DeregsiterOwnedUnit(node);

            // Deregister the node and its children.
            foreach (ISceneNode child in ((BaseSceneNode)node).EnumerateSubtreeIncludingDisabled())
                RemoveSceneNodeByInstanceID(child);
        }

        /// <summary>
        /// Moves a node from its current parent to a new parent.
        /// </summary>
        /// <param name="node">The node to move.</param>
        /// <param name="newParent">The destination parent.</param>
        /// <exception cref="ArgumentNullException">Thrown when either argument is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the destination rejects the node.</exception>
        public void MoveNode(ISceneNode node, ISceneNode newParent)
        {
            if (node == null)
                throw new ArgumentNullException(nameof(node));
            if (newParent == null)
                throw new ArgumentNullException(nameof(newParent));

            ISceneNode oldParent = node.GetParent();

            if (oldParent == null)
            {
                throw new InvalidOperationException(
                    $"Cannot move node \"{node.GetDisplayName()}\" because it has no parent."
                );
            }

            if (oldParent == newParent)
            {
                return;
            }

            if (!newParent.CanAcceptChild(node))
                throw new InvalidOperationException(
                    $"Cannot move '{node.GetDisplayName()}' to '{newParent.GetDisplayName()}'."
                );

            oldParent.RemoveChild(node);
            try
            {
                newParent.AddChild(node);
                node.SetParent(newParent);
            }
            catch
            {
                oldParent.AddChild(node);
                node.SetParent(oldParent);
                throw;
            }
        }

        /// <summary>
        /// Applies a batch of validated parent changes after releasing every old slot.
        /// </summary>
        /// <param name="moves">Distinct nodes with existing parents and validated destinations.</param>
        internal void ApplyNodeMoves(IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> moves)
        {
            foreach (var (node, _) in moves)
                node.GetParent().RemoveChild(node);

            foreach ((ISceneNode node, ContainerNode parent) in moves)
                parent.AddChild(node);
            foreach ((ISceneNode node, ContainerNode parent) in moves)
                node.SetParent(parent);
        }

        /// <summary>
        /// Retrieves a list of scene nodes by their Instance IDs.
        /// </summary>
        /// <typeparam name="T">The type of nodes to retrieve.</typeparam>
        /// <param name="instanceId">The Instance ID of the node to retrieve.</param>
        /// <param name="includeDisabled">Whether disabled nodes may be returned.</param>
        /// <returns>A list of scene nodes with the specified Instance IDs.</returns>
        public T GetSceneNodeByInstanceID<T>(string instanceId, bool includeDisabled = false)
            where T : class
        {
            if (string.IsNullOrEmpty(instanceId))
                return null;
            if (NodesByInstanceID.TryGetValue(instanceId, out ISceneNode node))
            {
                return includeDisabled || node.IsActive() ? node as T : null;
            }
            else
            {
                return null;
            }
        }

        /// <summary>
        /// Retrieves a list of scene nodes by their instance IDs.
        /// </summary>
        /// <param name="instanceIDs">The list of instance IDs to retrieve.</param>
        /// <returns>A list of scene nodes with the specified instance IDs.</returns>
        public List<ISceneNode> GetSceneNodesByInstanceIDs(List<string> instanceIDs)
        {
            List<ISceneNode> matchingNodes = new List<ISceneNode>();

            foreach (string instanceId in instanceIDs)
            {
                if (
                    NodesByInstanceID.TryGetValue(instanceId, out ISceneNode node)
                    && node.IsActive()
                )
                {
                    matchingNodes.Add(node);
                }
            }

            return matchingNodes;
        }

        /// <summary>
        /// Retrieves units by the specified owner's InstanceID and type T.
        /// </summary>
        /// <typeparam name="T">The type of units to retrieve.</typeparam>
        /// <param name="ownerInstanceId">The owner's InstanceID of the units.</param>
        /// <returns>A list of units of type T with the specified OwnerInstanceID.</returns>
        public List<T> GetSceneNodesByOwnerInstanceID<T>(string ownerInstanceId)
            where T : ISceneNode
        {
            return GetFactionByOwnerInstanceID(ownerInstanceId).GetOwnedUnitsByType<T>();
        }

        /// <summary>
        /// Retrieves all nodes of a specified type T, stopping further traversal of a branch when
        /// type T is found.
        /// </summary>
        /// <typeparam name="T">The scene-node type that stops traversal and is returned.</typeparam>
        /// <returns>The requested scene nodes by type.</returns>
        public List<T> GetSceneNodesByType<T>()
            where T : class
        {
            List<T> result = new List<T>();

            void Traverse(ISceneNode node)
            {
                if (!node.IsActive())
                    return;
                if (node is T typedNode)
                {
                    result.Add(typedNode);
                    return;
                }

                foreach (ISceneNode child in node.GetChildren())
                    Traverse(child);
            }

            Traverse(Galaxy);
            return result;
        }

        /// <summary>
        /// Retrieves every registered live scene node of a type, including nodes nested inside
        /// containers whose public child projection intentionally omits runtime participants.
        /// </summary>
        /// <typeparam name="T">The scene-node type to retrieve.</typeparam>
        /// <param name="includeDisabled">Whether disabled nodes may be returned.</param>
        /// <returns>All compatible registered nodes.</returns>
        public List<T> GetRegisteredSceneNodesByType<T>(bool includeDisabled = false)
            where T : class
        {
            return NodesByInstanceID
                .Values.Where(node => includeDisabled || node.IsActive())
                .OfType<T>()
                .ToList();
        }

        /// <summary>
        /// Registers a unit to the faction that owns the unit.
        /// </summary>
        /// <param name="node">The unit to register.</param>
        public void RegisterOwnedUnit(ISceneNode node)
        {
            if (node.OwnerInstanceID != null)
            {
                GetFactionByOwnerInstanceID(node.OwnerInstanceID).AddOwnedUnit(node);
            }
        }

        /// <summary>
        /// Deregisters a unit from the faction that owns the unit.
        /// </summary>
        /// <param name="node">The unit to deregister.</param>
        public void DeregsiterOwnedUnit(ISceneNode node)
        {
            if (node.OwnerInstanceID != null)
            {
                GetFactionByOwnerInstanceID(node.OwnerInstanceID).RemoveOwnedUnit(node);
            }
        }

        /// <summary>
        /// Returns the full pool of active game events.
        /// </summary>
        /// <returns>The active game events.</returns>
        public List<GameEvent> GetEventPool()
        {
            return _eventPool;
        }

        /// <summary>
        /// Removes the given event from the active event pool.
        /// </summary>
        /// <param name="gameEvent">The event to remove.</param>
        public void RemoveEvent(GameEvent gameEvent)
        {
            _eventPool.Remove(gameEvent);
        }

        /// <summary>
        /// Finds an active event by its instance ID.
        /// </summary>
        /// <param name="instanceId">The event's instance ID.</param>
        /// <returns>The matching event, or null if none is present in the pool.</returns>
        public GameEvent GetEventByInstanceID(string instanceId)
        {
            return _eventPool.Find(gameEvent => gameEvent.InstanceID == instanceId);
        }

        /// <summary>
        /// Returns a list of unrecruited officers that can be recruited by the specified owner Instance ID.
        /// </summary>
        /// <param name="ownerInstanceId">The owner Instance ID of the faction that can recruit the officers.</param>
        /// <returns>A list of unrecruited officers that can be recruited by the specified owner Instance ID.</returns>
        public List<Officer> GetUnrecruitedOfficers(string ownerInstanceId)
        {
            return _unrecruitedOfficers
                .Where(officer => officer.RecruitingFactionInstanceIDs.Contains(ownerInstanceId))
                .ToList();
        }

        /// <summary>
        /// Returns the complete unrecruited-officer pool.
        /// </summary>
        /// <returns>The officers awaiting recruitment.</returns>
        public List<Officer> GetUnrecruitedOfficers() => _unrecruitedOfficers;

        /// <summary>
        /// Removes an unrecruited officer from the game.
        /// </summary>
        /// <param name="officer">The officer to remove.</param>
        public void RemoveUnrecruitedOfficer(Officer officer)
        {
            _unrecruitedOfficers.Remove(officer);
        }

        /// <summary>
        /// Registers a scene node by instance ID.
        /// </summary>
        /// <param name="node">The scene node to register.</param>
        public void AddSceneNodeByInstanceID(ISceneNode node)
        {
            EnsureRuntimeIdentifier((BaseGameEntity)node);
            if (node is Officer officerToBind && Config != null)
                officerToBind.BindForceRules(Config.Jedi);
            try
            {
                NodesByInstanceID.Add(node.InstanceID, node);
                if (node is Officer officer)
                    _registeredOfficers.Add(officer);
            }
            catch (ArgumentException)
            {
                throw new InvalidOperationException(
                    $"Cannot add duplicate node \"{node.GetInstanceID()}\" and Display Name \"{node.GetDisplayName()}\" to scene."
                );
            }
        }

        /// <summary>
        /// Deregisters a scene node from the game.
        /// </summary>
        /// <param name="node">The scene node to deregister.</param>
        public void RemoveSceneNodeByInstanceID(ISceneNode node)
        {
            NodesByInstanceID.Remove(node.InstanceID);
            if (node is Officer officer)
                _registeredOfficers.Remove(officer);
        }

        /// <summary>
        /// Rebuilds runtime parent links, node registration, and faction ownership indexes.
        /// </summary>
        public void RebuildSceneState()
        {
            ClearSceneRegistration();
            InitializeSceneRoot(Galaxy);
            foreach (
                OffMapLocation location in PersistedOffMapLocations
                    ?? Enumerable.Empty<OffMapLocation>()
            )
                InitializeSceneRoot(location);

            foreach (ISceneNode node in NodesByInstanceID.Values)
                node.LastParentNode = string.IsNullOrEmpty(node.LastParentInstanceID)
                    ? null
                    : GetSceneNodeByInstanceID<ISceneNode>(node.LastParentInstanceID, true);
        }

        /// <summary>
        /// Disconnects the current scene before rebuilding its registration and ownership indexes.
        /// </summary>
        private void ClearSceneRegistration()
        {
            NodesByInstanceID.Clear();
            _registeredOfficers.Clear();
            foreach (Faction faction in _factions)
                faction.ClearOwnedUnits();
        }

        /// <summary>
        /// Rebuilds parent links and runtime indexes beneath one scene root.
        /// </summary>
        /// <param name="root">The root.</param>
        private void InitializeSceneRoot(ISceneNode root)
        {
            foreach (ISceneNode node in ((BaseSceneNode)root).EnumerateSubtreeIncludingDisabled())
            {
                if (node is Planet { IsDestroyed: true } planet)
                    NeutralizeDestroyedPlanet(planet);

                EnsureRuntimeIdentifier((BaseGameEntity)node);
                if (!NodesByInstanceID.ContainsKey(node.InstanceID))
                    AddSceneNodeByInstanceID(node);

                foreach (ISceneNode child in node.GetChildren(includeDisabled: true))
                {
                    string previousParentID = child.LastParentInstanceID;
                    child.SetParent(node);
                    child.LastParentInstanceID = previousParentID;
                }

                if (node.OwnerInstanceID != null)
                    RegisterOwnedUnit(node);
            }
        }
    }
}
