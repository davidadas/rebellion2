using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Units;

/// <summary>
/// Owns one custom-game configuration draft and its default/override relationships.
/// </summary>
internal sealed class CustomGameSettingsSession
{
    private const int _maximumResourceOutputPercent = 1000;
    private const int _maximumResourceProcessingPointsPerFacility = 500;

    internal sealed class GenerationEntry
    {
        internal NewGameSettingsCategory Category;
        internal string Section;
        internal string RowKey;
        internal string Key;
        internal string Label;
        internal string Description;
        internal string Column;
        internal int Minimum;
        internal int Maximum;
        internal Func<int> Read;
        internal Func<int> ReadDefault;
        internal Action<int> Write;
        internal Func<int, bool> IsValid;
    }

    internal sealed class ToggleEntry
    {
        internal string Key;
        internal string Label;
        internal string Description;
        internal Func<bool> Read;
        internal Action<bool> Write;
    }

    private readonly List<(
        string Key,
        string Section,
        string Label,
        string Description,
        bool AllowsFraction,
        double Minimum,
        bool MinimumExclusive,
        double? Maximum,
        double PlayerDefault,
        double AIDefault
    )> difficultyEntries = new();
    private readonly Dictionary<string, double> playerDraft = new();
    private readonly Dictionary<string, double> aiDraft = new();
    private readonly HashSet<string> aiCustomized = new();
    private readonly List<GenerationEntry> generationEntries = new();
    private readonly List<ToggleEntry> startingIntelligenceEntries = new();
    private readonly GameEventCategory[] eventCategories;
    private readonly GameSummary summaryDefaults;
    private readonly GameSummary summaryDraft;
    private readonly ContentPack activePack;
    private readonly GameGenerationConfig generationDefaults;
    private readonly GameGenerationConfig generationDraft;
    private readonly FacilityGenerationChanceEditor facilityChanceEditor;
    private readonly GarrisonRuleSettings garrisonDefaults;
    private readonly GarrisonRuleSettings garrisonDraft;
    private readonly MovementRuleSettings movementDefaults;
    private readonly MovementRuleSettings movementDraft;
    private int? aiDecisionTickInterval;
    private string currentDifficultySection;
    private string currentGenerationSection;

    internal IReadOnlyList<(
        string Key,
        string Section,
        string Label,
        string Description,
        bool AllowsFraction,
        double Minimum,
        bool MinimumExclusive,
        double? Maximum,
        double PlayerDefault,
        double AIDefault
    )> DifficultyEntries => difficultyEntries;

    internal IReadOnlyList<GenerationEntry> GenerationEntries => generationEntries;

    internal IReadOnlyList<ToggleEntry> StartingIntelligenceEntries => startingIntelligenceEntries;

    internal IReadOnlyList<GameEventCategory> EventCategories => eventCategories;

    internal ContentPack Pack => activePack;

    internal GameSummary Draft => summaryDraft;

    /// <summary>
    /// Creates an isolated editing session from active content and a launch summary.
    /// </summary>
    /// <param name="pack">The active content pack.</param>
    /// <param name="summary">The launch configuration to edit.</param>
    internal CustomGameSettingsSession(ContentPack pack, GameSummary summary)
    {
        activePack = pack ?? throw new ArgumentNullException(nameof(pack));
        if (summary == null)
            throw new ArgumentNullException(nameof(summary));

        summaryDefaults = GameLaunchContext.CreateDefaultSummary(pack);
        summaryDraft = summary.CreateCopy();
        summaryDefaults.Seed = summaryDraft.Seed;
        summaryDraft.StartingFactionIDs = summaryDefaults.StartingFactionIDs.ToArray();
        summaryDraft.PackID = summaryDefaults.PackID;
        summaryDraft.PackVersion = summaryDefaults.PackVersion;
        summaryDraft.ScenarioID = summaryDefaults.ScenarioID;
        summaryDraft.ModIDs = summaryDefaults.ModIDs.ToArray();
        summaryDraft.ModVersions = summaryDefaults.ModVersions.ToArray();
        summaryDraft.ModProjectFolders = summaryDefaults.ModProjectFolders.ToArray();
        summaryDraft.ModCodeHashes = summaryDefaults.ModCodeHashes.ToArray();
        if (!summaryDraft.StartingFactionIDs.Contains(summaryDraft.PlayerFactionID))
            summaryDraft.PlayerFactionID = summaryDefaults.PlayerFactionID;
        generationDefaults = pack.GameData.GenerationConfig.CreateCopy();
        generationDraft =
            summaryDraft.CustomSettings?.GenerationConfig?.CreateCopy()
            ?? pack.GameData.GenerationConfig.CreateCopy();
        facilityChanceEditor = new FacilityGenerationChanceEditor(pack.GameData.Buildings);
        garrisonDefaults = CreateGarrisonRules(pack.GameData.GameConfig.AI.Garrison);
        garrisonDraft =
            summaryDraft.CustomSettings?.GarrisonRules?.CreateCopy()
            ?? garrisonDefaults.CreateCopy();
        movementDefaults = new MovementRuleSettings { TravelSpeedPercent = 100 };
        movementDraft =
            summaryDraft.CustomSettings?.MovementRules?.CreateCopy()
            ?? movementDefaults.CreateCopy();
        aiDecisionTickInterval = summaryDraft.CustomSettings?.AIDecisionTickInterval;
        ReconcileFactionModifiers(generationDefaults, pack.GameData.Factions);
        ReconcileFactionModifiers(generationDraft, pack.GameData.Factions);
        ReconcileStartingIntelligence(generationDefaults);
        ReconcileStartingIntelligence(generationDraft);
        eventCategories = pack
            .GameData.GameEvents.Where(gameEvent =>
                gameEvent != null && gameEvent.Category != GameEventCategory.None
            )
            .Select(gameEvent => gameEvent.Category)
            .Distinct()
            .OrderBy(category => category)
            .ToArray();

        DifficultyModifiers playerDefaults = new DifficultyModifiers();
        DifficultyModifiers aiDefaults = ResolveAIDefaults(pack, summaryDraft.Difficulty);
        DifficultyModifiers playerValues =
            summaryDraft.CustomSettings?.PlayerDifficultyModifiers ?? playerDefaults;
        DifficultyModifiers aiValues =
            summaryDraft.CustomSettings?.AIDifficultyModifiers ?? aiDefaults;
        AddDifficultyEntries(playerDefaults, aiDefaults, playerValues, aiValues);
        if (summaryDraft.CustomSettings?.AIDifficultyModifiers != null)
        {
            foreach (var entry in difficultyEntries)
            {
                if (aiDraft[entry.Key] != entry.AIDefault)
                    aiCustomized.Add(entry.Key);
            }
        }

        BuildGenerationEntries(pack, summaryDraft);
    }

    /// <summary>
    /// Returns one current player or AI difficulty value.
    /// </summary>
    /// <param name="key">The stable modifier key.</param>
    /// <param name="ai">Whether to read the AI column.</param>
    /// <returns>The current draft value.</returns>
    internal double GetDifficultyValue(string key, bool ai) => (ai ? aiDraft : playerDraft)[key];

    /// <summary>
    /// Returns whether one difficulty value matches its active profile default.
    /// </summary>
    /// <param name="key">The stable modifier key.</param>
    /// <param name="ai">Whether to inspect the AI column.</param>
    /// <returns>True when the current value matches its default.</returns>
    internal bool IsDifficultyValueDefault(string key, bool ai)
    {
        var entry = difficultyEntries.Single(candidate => candidate.Key == key);
        return GetDifficultyValue(key, ai) == (ai ? entry.AIDefault : entry.PlayerDefault);
    }

    /// <summary>
    /// Applies a validated difficulty value from menu text.
    /// </summary>
    /// <param name="key">The stable modifier key.</param>
    /// <param name="ai">Whether to edit the AI column.</param>
    /// <param name="text">The entered value.</param>
    /// <returns>True when the value was accepted.</returns>
    internal bool TrySetDifficultyValue(string key, bool ai, string text)
    {
        var entry = difficultyEntries.Single(candidate => candidate.Key == key);
        if (
            !double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value
            )
            || !double.IsFinite(value)
            || (!entry.AllowsFraction && value != Math.Truncate(value))
            || (entry.MinimumExclusive ? value <= entry.Minimum : value < entry.Minimum)
            || (entry.Maximum.HasValue && value > entry.Maximum.Value)
            || (!entry.AllowsFraction && value is < int.MinValue or > int.MaxValue)
        )
            return false;

        Dictionary<string, double> draft = ai ? aiDraft : playerDraft;
        draft[key] = value;
        if (ai)
        {
            if (value == entry.AIDefault)
                aiCustomized.Remove(key);
            else
                aiCustomized.Add(key);
        }
        return true;
    }

    /// <summary>
    /// Restores one difficulty value and its profile-link state.
    /// </summary>
    /// <param name="key">The stable modifier key.</param>
    /// <param name="ai">Whether to reset the AI column.</param>
    internal void ResetDifficultyValue(string key, bool ai)
    {
        var entry = difficultyEntries.Single(candidate => candidate.Key == key);
        (ai ? aiDraft : playerDraft)[key] = ai ? entry.AIDefault : entry.PlayerDefault;
        if (ai)
            aiCustomized.Remove(key);
    }

    /// <summary>
    /// Applies a validated generation value from menu text.
    /// </summary>
    /// <param name="entry">The setting to edit.</param>
    /// <param name="text">The entered value.</param>
    /// <returns>True when the value was accepted.</returns>
    internal bool TrySetGenerationValue(GenerationEntry entry, string text)
    {
        if (
            !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            || value < entry.Minimum
            || value > entry.Maximum
            || (entry.IsValid != null && !entry.IsValid(value))
        )
            return false;

        entry.Write(value);
        return true;
    }

    /// <summary>
    /// Reads one current generation value.
    /// </summary>
    /// <param name="entry">The setting to read.</param>
    /// <returns>The current value.</returns>
    internal int GetGenerationValue(GenerationEntry entry) => entry.Read();

    /// <summary>
    /// Returns whether one generation value matches the active content default.
    /// </summary>
    /// <param name="entry">The setting to inspect.</param>
    /// <returns>True when the current value matches its default.</returns>
    internal bool IsGenerationValueDefault(GenerationEntry entry) =>
        entry.Read() == entry.ReadDefault();

    /// <summary>
    /// Restores one generation value from active content.
    /// </summary>
    /// <param name="entry">The setting to restore.</param>
    internal void ResetGenerationValue(GenerationEntry entry) => entry.Write(entry.ReadDefault());

    /// <summary>
    /// Applies a manually entered deterministic game seed.
    /// </summary>
    /// <param name="text">The entered signed integer.</param>
    /// <returns>True when the seed was accepted.</returns>
    internal bool TrySetSeed(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
            return false;

        summaryDraft.Seed = seed;
        return true;
    }

    /// <summary>
    /// Generates and selects a new game seed.
    /// </summary>
    internal void RandomizeSeed()
    {
        int current = summaryDraft.Seed;
        int next;
        do next = Guid.NewGuid().GetHashCode();
        while (next == current);
        summaryDraft.Seed = next;
    }

    /// <summary>
    /// Selects a player faction and rebuilds dependent generation settings.
    /// </summary>
    /// <param name="factionID">The selected faction instance ID.</param>
    internal void SetPlayerFaction(string factionID)
    {
        summaryDraft.PlayerFactionID = factionID;
        BuildGenerationEntries(activePack, summaryDraft);
    }

    /// <summary>
    /// Selects a difficulty and refreshes every profile-linked setting.
    /// </summary>
    /// <param name="difficulty">The selected difficulty.</param>
    internal void SetDifficulty(GameDifficulty difficulty)
    {
        summaryDraft.Difficulty = difficulty;
        UpdateAIDifficultyDefaults(difficulty);
        BuildGenerationEntries(activePack, summaryDraft);
    }

    /// <summary>
    /// Selects a galaxy size and rebuilds applicable generation settings.
    /// </summary>
    /// <param name="size">The selected galaxy size.</param>
    internal void SetGalaxySize(GameSize size)
    {
        summaryDraft.GalaxySize = size;
        BuildGenerationEntries(activePack, summaryDraft);
    }

    /// <summary>
    /// Selects a victory condition.
    /// </summary>
    /// <param name="condition">The selected victory condition.</param>
    internal void SetVictoryCondition(GameVictoryCondition condition) =>
        summaryDraft.VictoryCondition = condition;

    /// <summary>
    /// Returns whether a classified event category is enabled in the draft campaign.
    /// </summary>
    /// <param name="category">The category to inspect.</param>
    /// <returns>True when the category is enabled.</returns>
    internal bool IsEventCategoryEnabled(GameEventCategory category) =>
        generationDraft.IsEventCategoryEnabled(category);

    /// <summary>
    /// Enables or disables one classified event category in the draft campaign.
    /// </summary>
    /// <param name="category">The category to update.</param>
    /// <param name="enabled">Whether the category should be enabled.</param>
    internal void SetEventCategoryEnabled(GameEventCategory category, bool enabled)
    {
        if (category == GameEventCategory.None)
            return;

        HashSet<GameEventCategory> disabled = new HashSet<GameEventCategory>(
            (generationDraft.DisabledEventCategories ?? new List<GameEventCategory>()).Where(
                candidate => candidate != GameEventCategory.None
            )
        );
        if (enabled)
            disabled.Remove(category);
        else
            disabled.Add(category);

        generationDraft.DisabledEventCategories = disabled.OrderBy(candidate => candidate).ToList();
    }

    /// <summary>
    /// Restores defaults for one visible settings category.
    /// </summary>
    /// <param name="category">The category to restore.</param>
    internal void RestoreDefaults(NewGameSettingsCategory category)
    {
        if (category == NewGameSettingsCategory.GameSetup)
        {
            summaryDraft.PlayerFactionID = summaryDefaults.PlayerFactionID;
            summaryDraft.Difficulty = summaryDefaults.Difficulty;
            summaryDraft.GalaxySize = summaryDefaults.GalaxySize;
            summaryDraft.VictoryCondition = summaryDefaults.VictoryCondition;
            summaryDraft.ResourceAvailability = summaryDefaults.ResourceAvailability;
            generationDraft.DisabledEventCategories =
                generationDefaults.DisabledEventCategories?.ToList()
                ?? new List<GameEventCategory>();
            generationDraft.StartingIntelligence =
                generationDefaults.StartingIntelligence.ConvertAll(profile => profile.CreateCopy());
            summaryDraft.Seed = summaryDefaults.Seed;
            UpdateAIDifficultyDefaults(summaryDraft.Difficulty);
            BuildGenerationEntries(activePack, summaryDraft);
            return;
        }

        if (category == NewGameSettingsCategory.DifficultyModifiers)
        {
            foreach (var entry in difficultyEntries)
            {
                playerDraft[entry.Key] = entry.PlayerDefault;
                aiDraft[entry.Key] = entry.AIDefault;
            }
            aiCustomized.Clear();
            return;
        }

        foreach (
            GenerationEntry entry in generationEntries.Where(entry => entry.Category == category)
        )
            entry.Write(entry.ReadDefault());
    }

    /// <summary>
    /// Captures the complete launch configuration represented by this session.
    /// </summary>
    /// <returns>A detached launch summary.</returns>
    internal GameSummary CreateSummarySnapshot()
    {
        GameSummary snapshot = summaryDraft.CreateCopy();
        snapshot.CustomSettings = new CustomGameSettings
        {
            PlayerDifficultyModifiers = CreateModifiers(playerDraft),
            AIDifficultyModifiers = aiCustomized.Count == 0 ? null : CreateModifiers(aiDraft),
            GenerationConfig = generationDraft.CreateCopy(),
            GarrisonRules = garrisonDraft.CreateCopy(),
            MovementRules = movementDraft.CreateCopy(),
            AIDecisionTickInterval = aiDecisionTickInterval,
        };
        return snapshot;
    }

    /// <summary>
    /// Defines the supported difficulty fields and their starting values.
    /// </summary>
    /// <param name="playerDefaults">The player defaults.</param>
    /// <param name="aiDefaults">The selected AI profile.</param>
    /// <param name="playerValues">The initial player values.</param>
    /// <param name="aiValues">The initial AI values.</param>
    private void AddDifficultyEntries(
        DifficultyModifiers playerDefaults,
        DifficultyModifiers aiDefaults,
        DifficultyModifiers playerValues,
        DifficultyModifiers aiValues
    )
    {
        currentDifficultySection = GameText.Label("ECONOMY");
        Add(
            "mine-output",
            GameText.Label("Mine Output Modifier"),
            GameText.Get(
                "Setup.MiningSpeed",
                "How fast mines produce raw materials. Higher is faster. Range: 0% to 1,000%."
            ),
            false,
            0,
            false,
            _maximumResourceOutputPercent,
            playerDefaults.MineOutputPercent,
            aiDefaults.MineOutputPercent,
            playerValues.MineOutputPercent,
            aiValues.MineOutputPercent
        );
        Add(
            "refinery-output",
            GameText.Label("Refinery Output Modifier"),
            GameText.Get(
                "Setup.RefiningSpeed",
                "How fast refineries produce refined materials. Higher is faster. Range: 0% to 1,000%."
            ),
            false,
            0,
            false,
            _maximumResourceOutputPercent,
            playerDefaults.RefineryOutputPercent,
            aiDefaults.RefineryOutputPercent,
            playerValues.RefineryOutputPercent,
            aiValues.RefineryOutputPercent
        );
        Add(
            "maintenance",
            GameText.Label("Maintenance Modifier"),
            GameText.Get(
                "Setup.MaintenanceModifier",
                "Maintenance from each working mine and refinery pair. Higher supports more units. Range: 0% or higher."
            ),
            false,
            0,
            false,
            null,
            playerDefaults.MaintenanceCapacityPercent,
            aiDefaults.MaintenanceCapacityPercent,
            playerValues.MaintenanceCapacityPercent,
            aiValues.MaintenanceCapacityPercent
        );
        Add(
            "manufacturing-speed",
            GameText.Label("Manufacturing Speed Modifier"),
            GameText.Get(
                "Setup.ManufacturingSpeed",
                "How fast ships, fighters, troops, and facilities are built. Higher is faster. Range: 0% or higher."
            ),
            false,
            0,
            false,
            null,
            playerDefaults.ManufacturingSpeedPercent,
            aiDefaults.ManufacturingSpeedPercent,
            playerValues.ManufacturingSpeedPercent,
            aiValues.ManufacturingSpeedPercent
        );
        Add(
            "research-speed",
            GameText.Label("Research Speed Modifier"),
            GameText.Get(
                "Setup.ResearchSpeed",
                "How quickly technologies are unlocked. Higher is faster. Range: 0% or higher."
            ),
            false,
            0,
            false,
            null,
            playerDefaults.ResearchSpeedPercent,
            aiDefaults.ResearchSpeedPercent,
            playerValues.ResearchSpeedPercent,
            aiValues.ResearchSpeedPercent
        );

        currentDifficultySection = GameText.Label("MISSIONS AND INTELLIGENCE");
        Add(
            "mission-success",
            GameText.Label("Mission Success Bonus"),
            GameText.Get(
                "Setup.MissionSuccess",
                "Changes this faction's chance to complete missions successfully. Range: -100 to 100."
            ),
            false,
            -100,
            false,
            100,
            playerDefaults.MissionSuccessChancePoints,
            aiDefaults.MissionSuccessChancePoints,
            playerValues.MissionSuccessChancePoints,
            aiValues.MissionSuccessChancePoints
        );
        Add(
            "mission-foil",
            GameText.Label("Mission Foil Bonus"),
            GameText.Get(
                "Setup.MissionFoil",
                "Changes the chance that this faction's missions are detected and stopped. Range: -100 to 100."
            ),
            false,
            -100,
            false,
            100,
            playerDefaults.MissionFoilChancePoints,
            aiDefaults.MissionFoilChancePoints,
            playerValues.MissionFoilChancePoints,
            aiValues.MissionFoilChancePoints
        );
        Add(
            "mission-speed",
            GameText.Label("Mission Speed Bonus"),
            GameText.Get(
                "Setup.MissionSpeed",
                "How long this faction's missions take. Higher finishes them sooner. Range: 0% or higher."
            ),
            false,
            0,
            false,
            null,
            playerDefaults.MissionExecutionSpeedIncreasePercent,
            aiDefaults.MissionExecutionSpeedIncreasePercent,
            playerValues.MissionExecutionSpeedIncreasePercent,
            aiValues.MissionExecutionSpeedIncreasePercent
        );
        Add(
            "detection-rating",
            GameText.Label("Detection Rating Multiplier"),
            GameText.Get(
                "Setup.DetectionRating",
                "How easily this faction detects enemy missions. Higher improves detection. Range: greater than 0."
            ),
            true,
            0,
            true,
            null,
            playerDefaults.DetectionRatingMultiplier,
            aiDefaults.DetectionRatingMultiplier,
            playerValues.DetectionRatingMultiplier,
            aiValues.DetectionRatingMultiplier
        );
    }

    /// <summary>
    /// Resolves the authored AI defaults for the selected difficulty.
    /// </summary>
    /// <param name="pack">The active content pack.</param>
    /// <param name="difficulty">The selected new-game difficulty.</param>
    /// <returns>The configured modifiers, or neutral modifiers when the difficulty is absent.</returns>
    private static DifficultyModifiers ResolveAIDefaults(
        ContentPack pack,
        GameDifficulty difficulty
    )
    {
        if (
            pack.GameData.GameConfig.DifficultyModifiers.TryGetValue(
                difficulty,
                out DifficultyModifiers modifiers
            )
        )
            return modifiers;

        return new DifficultyModifiers();
    }

    /// <summary>
    /// Replaces unchanged AI values with the defaults for a newly selected difficulty.
    /// </summary>
    /// <param name="current">The newly selected difficulty.</param>
    private void UpdateAIDifficultyDefaults(GameDifficulty current)
    {
        DifficultyModifiers currentDefaults = ResolveAIDefaults(activePack, current);
        for (int index = 0; index < difficultyEntries.Count; index++)
        {
            var entry = difficultyEntries[index];
            double currentDefault = ReadDifficultyModifier(currentDefaults, entry.Key);
            if (!aiCustomized.Contains(entry.Key))
                aiDraft[entry.Key] = currentDefault;

            difficultyEntries[index] = (
                entry.Key,
                entry.Section,
                entry.Label,
                entry.Description,
                entry.AllowsFraction,
                entry.Minimum,
                entry.MinimumExclusive,
                entry.Maximum,
                entry.PlayerDefault,
                currentDefault
            );
        }
    }

    /// <summary>
    /// Reads one named value from a difficulty-modifier object.
    /// </summary>
    /// <param name="modifiers">The modifier object to inspect.</param>
    /// <param name="key">The stable modifier identity.</param>
    /// <returns>The selected modifier value.</returns>
    private static double ReadDifficultyModifier(DifficultyModifiers modifiers, string key)
    {
        return key switch
        {
            "mine-output" => modifiers.MineOutputPercent,
            "refinery-output" => modifiers.RefineryOutputPercent,
            "maintenance" => modifiers.MaintenanceCapacityPercent,
            "manufacturing-speed" => modifiers.ManufacturingSpeedPercent,
            "research-speed" => modifiers.ResearchSpeedPercent,
            "mission-success" => modifiers.MissionSuccessChancePoints,
            "mission-foil" => modifiers.MissionFoilChancePoints,
            "mission-speed" => modifiers.MissionExecutionSpeedIncreasePercent,
            "detection-rating" => modifiers.DetectionRatingMultiplier,
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
        };
    }

    /// <summary>
    /// Rebuilds faction modifier entries in active content order while retaining existing values.
    /// </summary>
    /// <param name="config">The launch configuration to reconcile.</param>
    /// <param name="factions">The active faction templates.</param>
    private static void ReconcileFactionModifiers(
        GameGenerationConfig config,
        IReadOnlyList<Faction> factions
    )
    {
        IReadOnlyList<FactionModifierConfig> existing =
            config.FactionModifiers ?? new List<FactionModifierConfig>();
        config.FactionModifiers = factions
            .Select(faction =>
            {
                FactionModifierConfig current = existing.FirstOrDefault(candidate =>
                    candidate.FactionID == faction.InstanceID
                );
                return new FactionModifierConfig
                {
                    FactionID = faction.InstanceID,
                    Settings = (current?.Settings ?? faction.Settings).CreateCopy(),
                };
            })
            .ToList();
    }

    /// <summary>
    /// Supplies visibility defaults for difficulties without a configured profile.
    /// </summary>
    /// <param name="config">The independent generation settings being edited.</param>
    private static void ReconcileStartingIntelligence(GameGenerationConfig config)
    {
        IReadOnlyList<StartingIntelligenceProfile> profiles =
            config.StartingIntelligence ?? new List<StartingIntelligenceProfile>();
        config.StartingIntelligence = Enum.GetValues(typeof(GameDifficulty))
            .Cast<GameDifficulty>()
            .Select(difficulty =>
                profiles.FirstOrDefault(profile => profile?.Difficulty == difficulty)
                ?? new StartingIntelligenceProfile { Difficulty = difficulty }
            )
            .ToList();
    }

    /// <summary>
    /// Builds numeric launch settings from the selected scenario and faction configuration.
    /// </summary>
    /// <param name="pack">The active content and scenario.</param>
    /// <param name="summary">The selected launch settings that determine applicable values.</param>
    private void BuildGenerationEntries(ContentPack pack, GameSummary summary)
    {
        generationEntries.Clear();
        BuildStartingIntelligenceEntries(summary.Difficulty);
        currentGenerationSection = GameText.Label("FACTION STARTING CONDITIONS");
        AddStartingResearchEntries(pack.GameData.Factions);
        AddOfficerEntries(pack.GameData.Factions, summary.GalaxySize);
        AddStartingForceEntries(pack.GameData.Factions, summary.GalaxySize);
        AddStartingUnitBonusEntries(pack.GameData.Factions, summary);
        AddGalaxyClassificationEntries(pack, summary);
        AddResourceEntries(summary.ResourceAvailability);
        currentGenerationSection = GameText.Label("STARTING PLANET SUPPORT");
        AddPlanetSupportEntries();
        currentGenerationSection = GameText.Label("STARTING FACILITIES");
        AddFacilityEntries();
        currentGenerationSection = GameText.Label("STARTING GARRISONS");
        AddStartingGarrisonEntries();
        currentGenerationSection = GameText.Label("LIVE GARRISON REQUIREMENTS");
        AddGarrisonRuleEntries();
        currentGenerationSection = GameText.Label("MOVEMENT");
        AddMovementRuleEntries();
        currentGenerationSection = GameText.Label("AI behavior");
        AddAIDecisionIntervalEntry();
        AddFactionModifierEntries(pack.GameData.Factions);
    }

    /// <summary>
    /// Builds starting exploration and category toggles for the selected difficulty.
    /// </summary>
    /// <param name="difficulty">The difficulty whose profile is being edited.</param>
    private void BuildStartingIntelligenceEntries(GameDifficulty difficulty)
    {
        StartingIntelligenceProfile profile = generationDraft.GetStartingIntelligence(difficulty);
        startingIntelligenceEntries.Clear();
        startingIntelligenceEntries.Add(
            new ToggleEntry
            {
                Key = "unexplored-planets",
                Label = GameText.Label("Start with unexplored planets"),
                Description = GameText.Get(
                    "Setup.UnexploredCore",
                    "Starts neutral and enemy planets unexplored, including Core worlds. Owned planets and scenario visibility exceptions remain known. Applies to every faction."
                ),
                Read = () => profile.StartWithUnexploredPlanets,
                Write = value => profile.StartWithUnexploredPlanets = value,
            }
        );
        startingIntelligenceEntries.Add(
            new ToggleEntry
            {
                Key = "reveal-agents",
                Label = GameText.Label("Reveal agents"),
                Description = GameText.Get(
                    "Setup.RevealPersonnel",
                    "Reveals foreign officers and special forces on initially explored Core worlds. Passengers of hidden fleets stay hidden. Scenario visibility exceptions always apply."
                ),
                Read = () => profile.RevealAgents,
                Write = value => profile.RevealAgents = value,
            }
        );
        startingIntelligenceEntries.Add(
            new ToggleEntry
            {
                Key = "reveal-fleets",
                Label = GameText.Label("Reveal fleets"),
                Description = GameText.Get(
                    "Setup.RevealFleets",
                    "Reveals foreign fleets on initially explored Core worlds. Stationed starfighters remain visible on those worlds. Scenario visibility exceptions always apply."
                ),
                Read = () => profile.RevealFleets,
                Write = value => profile.RevealFleets = value,
            }
        );
        startingIntelligenceEntries.Add(
            new ToggleEntry
            {
                Key = "reveal-buildings",
                Label = GameText.Label("Reveal buildings"),
                Description = GameText.Get(
                    "Setup.RevealBuildings",
                    "Reveals foreign buildings on initially explored Core worlds. Scenario visibility exceptions always apply."
                ),
                Read = () => profile.RevealBuildings,
                Write = value => profile.RevealBuildings = value,
            }
        );
    }

    /// <summary>
    /// Adds consumed numeric faction settings as tables with one column per faction.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    private void AddFactionModifierEntries(IReadOnlyList<Faction> factions)
    {
        currentGenerationSection = GameText.Label("ECONOMY");
        AddFactionModifierRow(
            factions,
            "refinement-multiplier",
            GameText.Label("Refinement Multiplier"),
            GameText.Get(
                "Setup.Supply",
                "Usable supply gained from raw and refined materials. Higher provides more supply. Range: 1 or higher."
            ),
            1,
            int.MaxValue,
            settings => settings.RefinementMultiplier,
            (settings, value) => settings.RefinementMultiplier = value
        );
        AddFactionModifierRow(
            factions,
            "resource-processing",
            GameText.Label("Maintenance per Pair"),
            GameText.Get(
                "Setup.Maintenance",
                "Maintenance from each working mine and refinery pair. Higher supports more units. Range: 1 to 500."
            ),
            1,
            _maximumResourceProcessingPointsPerFacility,
            settings => settings.ResourceProcessingPointsPerFacility,
            (settings, value) => settings.ResourceProcessingPointsPerFacility = value
        );

        currentGenerationSection = GameText.Label("UPRISINGS");
        AddFactionModifierRow(
            factions,
            "uprising-resistance",
            GameText.Label("Uprising Resistance"),
            GameText.Get(
                "Setup.UprisingSuppression",
                "Troop strength during uprising incidents when a ship provides sector suppression. Range: 1 or higher."
            ),
            1,
            int.MaxValue,
            settings => settings.UprisingResistance,
            (settings, value) => settings.UprisingResistance = value
        );

        currentGenerationSection = GameText.Label("POPULAR SUPPORT");
        AddFactionModifierRow(
            factions,
            "core-bombardment-penalty",
            GameText.Label("Core Bombardment Penalty"),
            GameText.Get(
                "Setup.CoreBombardment",
                "Sets the sector-wide support shift after civilian bombardment in a core sector."
            ),
            int.MinValue,
            int.MaxValue,
            settings => settings.CivilianBombardmentCoreSupportPenalty,
            (settings, value) => settings.CivilianBombardmentCoreSupportPenalty = value
        );
        AddFactionModifierRow(
            factions,
            "rim-bombardment-penalty",
            GameText.Label("Rim Bombardment Penalty"),
            GameText.Get(
                "Setup.RimBombardment",
                "Sets the sector-wide support shift after civilian bombardment in a rim sector."
            ),
            int.MinValue,
            int.MaxValue,
            settings => settings.CivilianBombardmentOuterRimSupportPenalty,
            (settings, value) => settings.CivilianBombardmentOuterRimSupportPenalty = value
        );
        AddFactionModifierRow(
            factions,
            "battle-loss-loyalty-divisor",
            GameText.Label("Battle-Loss Loyalty Divisor"),
            GameText.Get(
                "Setup.OfficerLoyalty",
                "How strongly battle losses affect officer loyalty. Higher reduces the effect. Range: 1 or higher."
            ),
            1,
            int.MaxValue,
            settings => settings.BattleLossLoyaltyDivisor,
            (settings, value) => settings.BattleLossLoyaltyDivisor = value
        );
    }

    /// <summary>
    /// Adds one faction-settings row with a cell for every active faction.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    /// <param name="rowKey">The stable row identity.</param>
    /// <param name="label">The visible row label.</param>
    /// <param name="description">The visible behavior description.</param>
    /// <param name="minimum">The inclusive minimum value.</param>
    /// <param name="maximum">The inclusive maximum value.</param>
    /// <param name="read">Reads the value from one faction's settings.</param>
    /// <param name="write">Writes the value to one faction's settings.</param>
    private void AddFactionModifierRow(
        IReadOnlyList<Faction> factions,
        string rowKey,
        string label,
        string description,
        int minimum,
        int maximum,
        Func<FactionSettings, int> read,
        Action<FactionSettings, int> write
    )
    {
        for (int factionIndex = 0; factionIndex < factions.Count; factionIndex++)
        {
            int index = factionIndex;
            Faction faction = factions[index];
            AddFactionModifierTableCell(
                rowKey,
                faction.InstanceID.ToLowerInvariant() + "-" + rowKey,
                label,
                description,
                faction.LocalizedName(),
                minimum,
                maximum,
                config => read(config.FactionModifiers[index].Settings),
                (config, value) => write(config.FactionModifiers[index].Settings, value)
            );
        }
    }

    /// <summary>
    /// Adds each faction's starting research level as a shared table row.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    private void AddStartingResearchEntries(IReadOnlyList<Faction> factions)
    {
        for (int factionIndex = 0; factionIndex < factions.Count; factionIndex++)
        {
            Faction faction = factions[factionIndex];
            string factionID = faction.InstanceID;
            AddGenerationTableCell(
                "starting-research",
                factionID.ToLowerInvariant() + "-starting-research",
                GameText.Label("Starting Research Level"),
                GameText.Get(
                    "Setup.StartingResearch",
                    "Research level available in every field when the game begins. Range: 0 or higher."
                ),
                faction.LocalizedName(),
                0,
                int.MaxValue,
                config => GetFactionSetup(config, factionID).StartingResearchLevel,
                (config, value) => GetFactionSetup(config, factionID).StartingResearchLevel = value
            );
        }
    }

    /// <summary>
    /// Adds each faction's recruitable-officer limit for the selected galaxy size.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    /// <param name="galaxySize">The selected galaxy size.</param>
    private void AddOfficerEntries(IReadOnlyList<Faction> factions, GameSize galaxySize)
    {
        foreach (Faction faction in factions)
        {
            string factionID = faction.InstanceID;
            AddGenerationTableCell(
                "starting-officers",
                factionID.ToLowerInvariant() + "-starting-officers",
                GameText.Label("Starting Officers"),
                GameText.Get(
                    "Setup.StartingOfficers",
                    "Most officers this faction can start with. Range: 0 or higher."
                ),
                faction.LocalizedName(),
                0,
                int.MaxValue,
                config => ReadOfficerCount(GetFactionSetup(config, factionID), galaxySize),
                (config, value) =>
                    WriteOfficerCount(GetFactionSetup(config, factionID), galaxySize, value)
            );
        }
    }

    /// <summary>
    /// Resolves one faction's generation setup by its stable instance ID.
    /// </summary>
    /// <param name="config">The generation configuration to inspect.</param>
    /// <param name="factionID">The faction instance ID.</param>
    /// <returns>The matching faction setup.</returns>
    private static FactionSetup GetFactionSetup(GameGenerationConfig config, string factionID) =>
        config.GalaxyClassification.FactionSetups.Single(setup => setup.FactionID == factionID);

    /// <summary>
    /// Reads one faction's officer count for a galaxy size.
    /// </summary>
    /// <param name="setup">The faction setup to inspect.</param>
    /// <param name="galaxySize">The selected galaxy size.</param>
    /// <returns>The configured officer count.</returns>
    private static int ReadOfficerCount(FactionSetup setup, GameSize galaxySize)
    {
        return galaxySize switch
        {
            GameSize.Small => setup.NumStartingOfficers.Small,
            GameSize.Medium => setup.NumStartingOfficers.Medium,
            GameSize.Large => setup.NumStartingOfficers.Large,
            _ => throw new ArgumentOutOfRangeException(nameof(galaxySize), galaxySize, null),
        };
    }

    /// <summary>
    /// Writes one faction's officer count for a galaxy size.
    /// </summary>
    /// <param name="setup">The faction setup to update.</param>
    /// <param name="galaxySize">The selected galaxy size.</param>
    /// <param name="value">The officer count.</param>
    private static void WriteOfficerCount(FactionSetup setup, GameSize galaxySize, int value)
    {
        switch (galaxySize)
        {
            case GameSize.Small:
                setup.NumStartingOfficers.Small = value;
                break;
            case GameSize.Medium:
                setup.NumStartingOfficers.Medium = value;
                break;
            case GameSize.Large:
                setup.NumStartingOfficers.Large = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(galaxySize), galaxySize, null);
        }
    }

    /// <summary>
    /// Adds each faction's variable starting-unit budget for the selected galaxy size.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    /// <param name="galaxySize">The selected galaxy size.</param>
    private void AddStartingForceEntries(IReadOnlyList<Faction> factions, GameSize galaxySize)
    {
        foreach (Faction faction in factions)
        {
            string factionID = faction.InstanceID;
            int budgetIndex = generationDefaults.UnitDeployment.FactionBudgets.FindIndex(budget =>
                budget.FactionID == factionID
            );
            if (budgetIndex < 0)
                continue;
            List<BudgetLevel> levels = generationDefaults
                .UnitDeployment
                .FactionBudgets[budgetIndex]
                .BudgetLevels;
            int levelIndex = levels.FindIndex(level => level.GalaxySize == (int)galaxySize);
            if (levelIndex < 0)
                levelIndex = 0;

            AddGenerationTableCell(
                "starting-forces",
                factionID.ToLowerInvariant() + "-starting-forces",
                GameText.Label("Extra Starting Forces %"),
                GameText.Get(
                    "Setup.StartingForces",
                    "Share of spare maintenance capacity used for extra starting ships, fighters, troops, and special forces. Range: 0% to 100%."
                ),
                faction.LocalizedName(),
                0,
                100,
                config =>
                    config
                        .UnitDeployment
                        .FactionBudgets[budgetIndex]
                        .BudgetLevels[levelIndex]
                        .Percentage,
                (config, value) =>
                    config
                        .UnitDeployment
                        .FactionBudgets[budgetIndex]
                        .BudgetLevels[levelIndex]
                        .Percentage = value
            );
        }
    }

    /// <summary>
    /// Adds the AI-only category budgets already consumed by starting-unit generation.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    /// <param name="summary">The selected difficulty, galaxy size, and player faction.</param>
    private void AddStartingUnitBonusEntries(IReadOnlyList<Faction> factions, GameSummary summary)
    {
        AddStartingUnitBonusRow(
            factions,
            summary,
            StartingUnitBudgetCategory.Starfighter,
            "starting-starfighter-bonus",
            GameText.Label("AI Starfighter Bonus %"),
            GameText.Get(
                "Setup.StartingStarfighters",
                "Additional share of spare maintenance capacity used only for AI starfighters. This stacks with Extra Starting Forces. Range: 0% to 100%."
            )
        );
        AddStartingUnitBonusRow(
            factions,
            summary,
            StartingUnitBudgetCategory.Regiment,
            "starting-regiment-bonus",
            GameText.Label("AI Regiment Bonus %"),
            GameText.Get(
                "Setup.StartingRegiments",
                "Additional share of spare maintenance capacity used only for AI regiments. This stacks with Extra Starting Forces. Range: 0% to 100%."
            )
        );
    }

    /// <summary>
    /// Adds one category-specific starting-unit budget for every AI-controlled faction.
    /// </summary>
    /// <param name="factions">The active faction templates in display order.</param>
    /// <param name="summary">The selected difficulty, galaxy size, and player faction.</param>
    /// <param name="category">Unit category eligible for the additional budget.</param>
    /// <param name="rowKey">Stable identity shared by the row's faction cells.</param>
    /// <param name="label">Visible setting label.</param>
    /// <param name="description">Visible setting description.</param>
    private void AddStartingUnitBonusRow(
        IReadOnlyList<Faction> factions,
        GameSummary summary,
        StartingUnitBudgetCategory category,
        string rowKey,
        string label,
        string description
    )
    {
        foreach (
            Faction faction in factions.Where(faction =>
                faction.InstanceID != summary.PlayerFactionID
            )
        )
        {
            string factionID = faction.InstanceID;
            if (
                generationDefaults.UnitDeployment.FactionBudgets.All(budget =>
                    budget.FactionID != factionID
                )
            )
                continue;

            AddGenerationTableCell(
                rowKey,
                factionID.ToLowerInvariant() + "-" + rowKey,
                label,
                description,
                faction.LocalizedName(),
                0,
                100,
                config =>
                    StartingUnitBudgetEditor.ReadAIOnlyBonus(
                        config,
                        factionID,
                        summary.Difficulty,
                        category,
                        summary.GalaxySize
                    ),
                (config, value) =>
                    StartingUnitBudgetEditor.WriteAIOnlyBonus(
                        config,
                        factionID,
                        summary.Difficulty,
                        category,
                        summary.GalaxySize,
                        value
                    )
            );
        }
    }

    /// <summary>
    /// Adds base and conditional core-planet ownership percentages for every faction.
    /// </summary>
    /// <param name="pack">The active content and scenario.</param>
    /// <param name="summary">The selected difficulty and player faction.</param>
    private void AddGalaxyClassificationEntries(ContentPack pack, GameSummary summary)
    {
        for (
            int bucketIndex = 0;
            bucketIndex < generationDefaults.GalaxyClassification.FactionBuckets.Count;
            bucketIndex++
        )
        {
            int index = bucketIndex;
            FactionBucketConfig bucket = generationDefaults.GalaxyClassification.FactionBuckets[
                index
            ];
            string factionLabel =
                pack.GameData.Factions.FirstOrDefault(faction =>
                        faction.InstanceID == bucket.FactionID
                    )
                    ?.LocalizedName()
                ?? bucket.FactionID;
            string factionKey = bucket.FactionID.ToLowerInvariant();
            PlayerControllerType controller =
                bucket.FactionID == summary.PlayerFactionID
                    ? PlayerControllerType.Human
                    : PlayerControllerType.AI;
            int overrideIndex = bucket.Overrides.FindIndex(candidate =>
                candidate.Difficulty == summary.Difficulty && candidate.ControllerType == controller
            );
            Func<GameGenerationConfig, int> readStrong =
                overrideIndex < 0
                    ? config => config.GalaxyClassification.FactionBuckets[index].StrongPct
                    : config =>
                        config
                            .GalaxyClassification
                            .FactionBuckets[index]
                            .Overrides[overrideIndex]
                            .StrongPct;
            Action<GameGenerationConfig, int> writeStrong =
                overrideIndex < 0
                    ? (config, value) =>
                        config.GalaxyClassification.FactionBuckets[index].StrongPct = value
                    : (config, value) =>
                        config
                            .GalaxyClassification
                            .FactionBuckets[index]
                            .Overrides[overrideIndex]
                            .StrongPct = value;
            Func<GameGenerationConfig, int> readWeak =
                overrideIndex < 0
                    ? config => config.GalaxyClassification.FactionBuckets[index].WeakPct
                    : config =>
                        config
                            .GalaxyClassification
                            .FactionBuckets[index]
                            .Overrides[overrideIndex]
                            .WeakPct;
            Action<GameGenerationConfig, int> writeWeak =
                overrideIndex < 0
                    ? (config, value) =>
                        config.GalaxyClassification.FactionBuckets[index].WeakPct = value
                    : (config, value) =>
                        config
                            .GalaxyClassification
                            .FactionBuckets[index]
                            .Overrides[overrideIndex]
                            .WeakPct = value;
            AddGenerationTableCell(
                "strong-core-worlds",
                factionKey + "-strong",
                GameText.Label("Strong Core Worlds %"),
                GameText.Get(
                    "Setup.StrongWorlds",
                    "Core worlds this faction starts owning with strong popular support. Range: 0% to 100%."
                ),
                factionLabel,
                0,
                100,
                readStrong,
                writeStrong
            );
            AddGenerationTableCell(
                "weak-core-worlds",
                factionKey + "-weak",
                GameText.Label("Weak Core Worlds %"),
                GameText.Get(
                    "Setup.WeakWorlds",
                    "Core worlds this faction starts owning with weak popular support. Range: 0% to 100%."
                ),
                factionLabel,
                0,
                100,
                readWeak,
                writeWeak
            );
        }
    }

    /// <summary>
    /// Adds consumed numeric fields from the selected planet-resource profile.
    /// </summary>
    /// <param name="availability">The selected resource-availability level.</param>
    private void AddResourceEntries(GameResourceAvailability availability)
    {
        int index = generationDefaults.PlanetResources.Profiles.FindIndex(profile =>
            profile.Availability == availability
        );
        if (index < 0)
        {
            index = generationDefaults.PlanetResources.Profiles.FindIndex(profile =>
                profile.Availability == GameResourceAvailability.Normal
            );
        }
        if (index < 0)
            index = 0;

        PlanetResourceProfile profile = generationDefaults.PlanetResources.Profiles[index];
        string key = profile.Availability.ToString().ToLowerInvariant();
        currentGenerationSection = GameText.Label("PLANET ENERGY");
        AddResourceDiceColumn(
            index,
            key,
            GameText.Label("energy"),
            "core-energy",
            GameText.Label("energy"),
            GameText.Label("Core"),
            candidate => candidate.CoreEnergy
        );
        AddResourceDiceColumn(
            index,
            key,
            GameText.Label("energy"),
            "rim-energy",
            GameText.Label("energy"),
            GameText.Label("Rim"),
            candidate => candidate.RimEnergy
        );
        currentGenerationSection = GameText.Label("RAW MATERIALS");
        AddResourceDiceColumn(
            index,
            key,
            "materials",
            "core-materials",
            GameText.Label("raw materials"),
            GameText.Label("Core"),
            candidate => candidate.CoreRawMaterials
        );
        AddResourceDiceColumn(
            index,
            key,
            "materials",
            "rim-materials",
            GameText.Label("raw materials"),
            GameText.Label("Rim"),
            candidate => candidate.RimRawMaterials
        );
        currentGenerationSection = GameText.Label("PLANET RESOURCE LIMITS");
        AddGenerationTableCell(
            key + "-resource-minimum",
            key + "-energy-min",
            GameText.Label("Minimum"),
            GameText.Get(
                "Setup.MinimumResources",
                "Fewest resource points a planet can start with. Range: 0 or higher."
            ),
            GameText.Label("Energy"),
            0,
            int.MaxValue,
            config => config.PlanetResources.Profiles[index].EnergyMin,
            (config, value) => config.PlanetResources.Profiles[index].EnergyMin = value,
            (config, value) => value <= config.PlanetResources.Profiles[index].EnergyMax
        );
        AddGenerationTableCell(
            key + "-resource-minimum",
            key + "-materials-min",
            GameText.Label("Minimum"),
            GameText.Get(
                "Setup.MinimumResources",
                "Fewest resource points a planet can start with. Range: 0 or higher."
            ),
            GameText.Label("Raw Materials"),
            0,
            int.MaxValue,
            config => config.PlanetResources.Profiles[index].RawMaterialsMin,
            (config, value) => config.PlanetResources.Profiles[index].RawMaterialsMin = value,
            (config, value) => value <= config.PlanetResources.Profiles[index].RawMaterialsMax
        );
        AddGenerationTableCell(
            key + "-resource-maximum",
            key + "-energy-max",
            GameText.Label("Maximum"),
            GameText.Get(
                "Setup.MaximumResources",
                "Most resource points a planet can start with. Range: 0 or higher."
            ),
            GameText.Label("Energy"),
            0,
            int.MaxValue,
            config => config.PlanetResources.Profiles[index].EnergyMax,
            (config, value) => config.PlanetResources.Profiles[index].EnergyMax = value,
            (config, value) => value >= config.PlanetResources.Profiles[index].EnergyMin
        );
        AddGenerationTableCell(
            key + "-resource-maximum",
            key + "-materials-max",
            GameText.Label("Maximum"),
            GameText.Get(
                "Setup.MaximumResources",
                "Most resource points a planet can start with. Range: 0 or higher."
            ),
            GameText.Label("Raw Materials"),
            0,
            int.MaxValue,
            config => config.PlanetResources.Profiles[index].RawMaterialsMax,
            (config, value) => config.PlanetResources.Profiles[index].RawMaterialsMax = value,
            (config, value) => value >= config.PlanetResources.Profiles[index].RawMaterialsMin
        );
        currentGenerationSection = GameText.Label("RIM COLONIZATION");
        AddGeneration(
            NewGameSettingsCategory.WorldGeneration,
            key + "-rim-colonization",
            GameText.Label("Rim Colonization Chance %"),
            GameText.Get(
                "Setup.ColonizedRim",
                "Chance that an unclaimed rim world starts colonized. Range: 0% to 100%."
            ),
            0,
            100,
            config => config.PlanetResources.Profiles[index].RimColonizationPct,
            (config, value) => config.PlanetResources.Profiles[index].RimColonizationPct = value
        );
    }

    /// <summary>
    /// Adds one Core or Rim column for a resource-roll table.
    /// </summary>
    /// <param name="profileIndex">The owning resource-profile index.</param>
    /// <param name="profileKey">The resource-profile key.</param>
    /// <param name="resourceKey">The shared resource row-key prefix.</param>
    /// <param name="formulaKey">The formula key.</param>
    /// <param name="resourceLabel">The resource name used in help text.</param>
    /// <param name="column">The Core or Rim column label.</param>
    /// <param name="select">Selects the formula from a profile.</param>
    private void AddResourceDiceColumn(
        int profileIndex,
        string profileKey,
        string resourceKey,
        string formulaKey,
        string resourceLabel,
        string column,
        Func<PlanetResourceProfile, DiceFormula> select
    )
    {
        string prefix = profileKey + "-" + formulaKey;
        AddGenerationTableCell(
            profileKey + "-" + resourceKey + "-base",
            prefix + "-base",
            GameText.Label("Starting Amount"),
            GameText.Format(
                "Setup.StartingAmount",
                $"Amount of {resourceLabel} each planet starts with before random bonuses. Range: 0 or higher."
            ),
            column,
            0,
            int.MaxValue,
            config => select(config.PlanetResources.Profiles[profileIndex]).Base,
            (config, value) => select(config.PlanetResources.Profiles[profileIndex]).Base = value
        );
        AddGenerationTableCell(
            profileKey + "-" + resourceKey + "-random-1",
            prefix + "-random-1",
            GameText.Label("Random Bonus"),
            GameText.Format(
                "Setup.FirstBonus",
                $"Largest first random {resourceLabel} bonus a planet can receive. Range: 0 or higher."
            ),
            column,
            0,
            int.MaxValue,
            config => select(config.PlanetResources.Profiles[profileIndex]).Random1,
            (config, value) => select(config.PlanetResources.Profiles[profileIndex]).Random1 = value
        );
        AddGenerationTableCell(
            profileKey + "-" + resourceKey + "-random-2",
            prefix + "-random-2",
            GameText.Label("Secondary Bonus"),
            GameText.Format(
                "Setup.SecondBonus",
                $"Largest second random {resourceLabel} bonus a planet can receive. Range: 0 or higher."
            ),
            column,
            0,
            int.MaxValue,
            config => select(config.PlanetResources.Profiles[profileIndex]).Random2,
            (config, value) => select(config.PlanetResources.Profiles[profileIndex]).Random2 = value
        );
    }

    /// <summary>
    /// Adds the consumed starting-support formulas.
    /// </summary>
    private void AddPlanetSupportEntries()
    {
        AddSupportFormulaEntries(
            "strong",
            GameText.Label("Strong"),
            config => config.PlanetSupport.Strong
        );
        AddSupportFormulaEntries(
            "weak",
            GameText.Label("Weak"),
            config => config.PlanetSupport.Weak
        );
        AddSupportFormulaEntries(
            "neutral",
            GameText.Label("Neutral"),
            config => config.PlanetSupport.Neutral
        );
    }

    /// <summary>
    /// Adds one support formula's base and inclusive random range.
    /// </summary>
    /// <param name="key">The support bucket key.</param>
    /// <param name="label">The support bucket label.</param>
    /// <param name="select">Selects the formula from a generation configuration.</param>
    private void AddSupportFormulaEntries(
        string key,
        string label,
        Func<GameGenerationConfig, SupportFormula> select
    )
    {
        AddGenerationTableCell(
            "support-base",
            key + "-support-base",
            GameText.Label("Base Support"),
            GameText.Get(
                "Setup.BaseSupport",
                "Popular support before the random bonus. Range: 0% to 100%."
            ),
            label,
            0,
            100,
            config => select(config).Base,
            (config, value) => select(config).Base = value
        );
        AddGenerationTableCell(
            "support-random",
            key + "-support-random",
            GameText.Label("Random Bonus"),
            GameText.Get(
                "Setup.SupportBonus",
                "Largest random popular-support bonus at game start. Range: 0% to 100%."
            ),
            label,
            0,
            100,
            config => select(config).Random,
            (config, value) => select(config).Random = value
        );
    }

    /// <summary>
    /// Adds player-meaningful facility-generation controls.
    /// </summary>
    private void AddFacilityEntries()
    {
        AddGenerationTableCell(
            "mine-chance-per-resource",
            "core-mine-multiplier",
            GameText.Label("Mine Chance per Resource %"),
            GameText.Get(
                "Setup.MineChance",
                "Extra chance to place a mine for each raw material without one. Range: 0% or higher."
            ),
            GameText.Label("Core"),
            0,
            int.MaxValue,
            config => config.FacilityGeneration.CoreMineMultiplier,
            (config, value) => config.FacilityGeneration.CoreMineMultiplier = value
        );
        AddGenerationTableCell(
            "mine-chance-per-resource",
            "rim-mine-multiplier",
            GameText.Label("Mine Chance per Resource %"),
            GameText.Get(
                "Setup.MineChance",
                "Extra chance to place a mine for each raw material without one. Range: 0% or higher."
            ),
            GameText.Label("Rim"),
            0,
            int.MaxValue,
            config => config.FacilityGeneration.RimMineMultiplier,
            (config, value) => config.FacilityGeneration.RimMineMultiplier = value
        );

        AddFacilityChanceEntries(
            BuildingType.Refinery,
            "starting-refinery-chance",
            GameText.Label("Refinery Chance %"),
            GameText.Get(
                "Setup.RefineryChance",
                "Chance that a non-mine starting facility roll places a refinery. Increasing it uses otherwise empty outcomes."
            )
        );
        AddFacilityChanceEntries(
            BuildingType.Shipyard,
            "starting-shipyard-chance",
            GameText.Label("Shipyard Chance %"),
            GameText.Get(
                "Setup.ShipyardChance",
                "Chance that a non-mine starting facility roll places a shipyard. Increasing it uses otherwise empty outcomes."
            )
        );
        AddFacilityChanceEntries(
            BuildingType.TrainingFacility,
            "starting-training-facility-chance",
            GameText.Label("Training Facility Chance %"),
            GameText.Get(
                "Setup.TrainingChance",
                "Chance that a non-mine starting facility roll places a training facility. Increasing it uses otherwise empty outcomes."
            )
        );
        AddFacilityChanceEntries(
            BuildingType.ConstructionFacility,
            "starting-construction-yard-chance",
            GameText.Label("Construction Yard Chance %"),
            GameText.Get(
                "Setup.YardChance",
                "Chance that a non-mine starting facility roll places a construction yard. Increasing it uses otherwise empty outcomes."
            )
        );
    }

    /// <summary>
    /// Adds core and rim chance controls for one starting-facility category.
    /// </summary>
    /// <param name="buildingType">Facility category to expose.</param>
    /// <param name="rowKey">Stable identity shared by the regional cells.</param>
    /// <param name="label">Visible setting label.</param>
    /// <param name="description">Visible setting description.</param>
    private void AddFacilityChanceEntries(
        BuildingType buildingType,
        string rowKey,
        string label,
        string description
    )
    {
        AddFacilityChanceEntry(
            true,
            "core",
            GameText.Label("Core"),
            buildingType,
            rowKey,
            label,
            description
        );
        AddFacilityChanceEntry(
            false,
            "rim",
            GameText.Label("Rim"),
            buildingType,
            rowKey,
            label,
            description
        );
    }

    /// <summary>
    /// Adds one regional chance control when the active facility table supports that category.
    /// </summary>
    /// <param name="core">Whether the control edits the core-region table.</param>
    /// <param name="regionKey">Stable key for the selected region.</param>
    /// <param name="regionLabel">Visible label for the selected region.</param>
    /// <param name="buildingType">Facility category to expose.</param>
    /// <param name="rowKey">Stable identity shared by the regional cells.</param>
    /// <param name="label">Visible setting label.</param>
    /// <param name="description">Visible setting description.</param>
    private void AddFacilityChanceEntry(
        bool core,
        string regionKey,
        string regionLabel,
        BuildingType buildingType,
        string rowKey,
        string label,
        string description
    )
    {
        if (!facilityChanceEditor.CanEdit(generationDefaults, core, buildingType))
            return;

        AddGenerationTableCell(
            rowKey,
            regionKey + "-" + rowKey,
            label,
            description,
            regionLabel,
            0,
            100,
            config => facilityChanceEditor.GetChance(config, core, buildingType),
            (config, value) => facilityChanceEditor.TrySetChance(config, core, buildingType, value),
            (config, value) => facilityChanceEditor.CanSetChance(config, core, buildingType, value)
        );
    }

    /// <summary>
    /// Adds starting garrison controls for planets with low support.
    /// </summary>
    private void AddStartingGarrisonEntries()
    {
        AddGeneration(
            NewGameSettingsCategory.WorldGeneration,
            "uprising-prevention-threshold",
            GameText.Label("Starting Garrison Support Threshold %"),
            GameText.Get(
                "Setup.StartingGarrison",
                "Planets below this owner support start with garrison troops. Range: 0% to 100%."
            ),
            0,
            100,
            config => config.UnitDeployment.UprisingPreventionThreshold,
            (config, value) => config.UnitDeployment.UprisingPreventionThreshold = value
        );
        AddGeneration(
            NewGameSettingsCategory.WorldGeneration,
            "support-deficit-per-garrison",
            GameText.Label("Starting Support Deficit per Garrison Unit"),
            GameText.Get(
                "Setup.AdditionalGarrison",
                "One starting garrison troop is added for each amount of missing owner support. Range: 1 or higher."
            ),
            1,
            int.MaxValue,
            config => config.UnitDeployment.SupportDeficitPerGarrisonTroop,
            (config, value) => config.UnitDeployment.SupportDeficitPerGarrisonTroop = value
        );
    }

    /// <summary>
    /// Adds live support-based garrison requirement controls.
    /// </summary>
    private void AddGarrisonRuleEntries()
    {
        AddGarrisonRule(
            "garrison-support-threshold",
            GameText.Label("Garrison Support Threshold %"),
            GameText.Get(
                "Setup.GarrisonSupport",
                "Owned planets at or above this support require no garrison. Range: 0% to 100%."
            ),
            0,
            100,
            rules => rules.SupportThreshold,
            (rules, value) => rules.SupportThreshold = value
        );
        AddGarrisonRule(
            "garrison-support-deficit-per-regiment",
            GameText.Label("Support Deficit per Required Regiment"),
            GameText.Get(
                "Setup.GarrisonRatio",
                "One regiment is required for each amount of support below the threshold. Higher values require fewer regiments. Range: 1 or higher."
            ),
            1,
            int.MaxValue,
            rules => rules.SupportDeficitPerRegiment,
            (rules, value) => rules.SupportDeficitPerRegiment = value
        );
        AddGarrisonRule(
            "garrison-uprising-multiplier",
            GameText.Label("Uprising Garrison Multiplier"),
            GameText.Get(
                "Setup.GarrisonUprising",
                "Multiplies the required garrison while a planet is in uprising. Range: 1 or higher."
            ),
            1,
            int.MaxValue,
            rules => rules.UprisingMultiplier,
            (rules, value) => rules.UprisingMultiplier = value
        );
    }

    /// <summary>
    /// Adds the campaign-wide strategic travel-speed control.
    /// </summary>
    private void AddMovementRuleEntries()
    {
        generationEntries.Add(
            new GenerationEntry
            {
                Category = NewGameSettingsCategory.WorldGeneration,
                Section = currentGenerationSection,
                RowKey = "travel-speed",
                Key = "travel-speed",
                Label = GameText.Label("Travel Speed %"),
                Description = GameText.Get(
                    "Setup.TravelSpeed",
                    "Speed of travel between planets. Higher values shorten travel time. Range: 1% or higher."
                ),
                Minimum = 1,
                Maximum = int.MaxValue,
                Read = () => movementDraft.TravelSpeedPercent,
                ReadDefault = () => movementDefaults.TravelSpeedPercent,
                Write = value => movementDraft.TravelSpeedPercent = value,
            }
        );
    }

    /// <summary>
    /// Adds the campaign's override for the interval between AI strategic decisions.
    /// </summary>
    private void AddAIDecisionIntervalEntry()
    {
        generationEntries.Add(
            new GenerationEntry
            {
                Category = NewGameSettingsCategory.WorldGeneration,
                Section = currentGenerationSection,
                RowKey = "ai-decision-interval",
                Key = "ai-decision-interval",
                Label = GameText.Label("AI decision interval (ticks)"),
                Description = GameText.Get(
                    "Setup.AssignmentInterval",
                    "Ticks between new AI assignments. Higher values slow decisions. Existing fleet orders continue every tick. Minimum: 1."
                ),
                Minimum = 1,
                Maximum = int.MaxValue,
                Read = () =>
                    aiDecisionTickInterval
                    ?? activePack.GameData.GameConfig.AI.GetDecisionTickInterval(
                        summaryDraft.Difficulty
                    ),
                ReadDefault = () =>
                    activePack.GameData.GameConfig.AI.GetDecisionTickInterval(
                        summaryDraft.Difficulty
                    ),
                Write = value =>
                    aiDecisionTickInterval =
                        value
                        == activePack.GameData.GameConfig.AI.GetDecisionTickInterval(
                            summaryDraft.Difficulty
                        )
                            ? null
                            : value,
            }
        );
    }

    /// <summary>
    /// Registers one validated live garrison rule.
    /// </summary>
    /// <param name="key">The stable setting identity.</param>
    /// <param name="label">The visible value name.</param>
    /// <param name="description">The visible behavior description.</param>
    /// <param name="minimum">The inclusive minimum value.</param>
    /// <param name="maximum">The inclusive maximum value.</param>
    /// <param name="read">Reads a value from garrison settings.</param>
    /// <param name="write">Writes a value to garrison settings.</param>
    private void AddGarrisonRule(
        string key,
        string label,
        string description,
        int minimum,
        int maximum,
        Func<GarrisonRuleSettings, int> read,
        Action<GarrisonRuleSettings, int> write
    )
    {
        generationEntries.Add(
            new GenerationEntry
            {
                Category = NewGameSettingsCategory.WorldGeneration,
                Section = currentGenerationSection,
                RowKey = key,
                Key = key,
                Label = label,
                Description = description,
                Minimum = minimum,
                Maximum = maximum,
                Read = () => read(garrisonDraft),
                ReadDefault = () => read(garrisonDefaults),
                Write = value => write(garrisonDraft, value),
            }
        );
    }

    /// <summary>
    /// Registers one validated integer setting from the launch-specific generation config.
    /// </summary>
    /// <param name="category">The settings page containing the value.</param>
    /// <param name="key">The stable row identity.</param>
    /// <param name="label">The visible value name.</param>
    /// <param name="description">The visible behavior description.</param>
    /// <param name="minimum">The inclusive minimum value.</param>
    /// <param name="maximum">The inclusive maximum value.</param>
    /// <param name="read">Reads the value from a generation config.</param>
    /// <param name="write">Writes the value to a generation config.</param>
    /// <param name="isValid">Optional validation involving another config value.</param>
    private void AddGeneration(
        NewGameSettingsCategory category,
        string key,
        string label,
        string description,
        int minimum,
        int maximum,
        Func<GameGenerationConfig, int> read,
        Action<GameGenerationConfig, int> write,
        Func<GameGenerationConfig, int, bool> isValid = null
    )
    {
        generationEntries.Add(
            new GenerationEntry
            {
                Category = category,
                Section = currentGenerationSection,
                RowKey = key,
                Key = key,
                Label = label,
                Description = description,
                Minimum = minimum,
                Maximum = maximum,
                Read = () => read(generationDraft),
                ReadDefault = () => read(generationDefaults),
                Write = value => write(generationDraft, value),
                IsValid = isValid == null ? null : value => isValid(generationDraft, value),
            }
        );
    }

    /// <summary>
    /// Registers one validated integer cell in a world-generation table.
    /// </summary>
    /// <param name="rowKey">The stable identity shared by cells in one row.</param>
    /// <param name="key">The stable cell identity.</param>
    /// <param name="label">The visible row label.</param>
    /// <param name="description">The visible row description.</param>
    /// <param name="column">The visible column label.</param>
    /// <param name="minimum">The inclusive minimum value.</param>
    /// <param name="maximum">The inclusive maximum value.</param>
    /// <param name="read">Reads the value from a generation config.</param>
    /// <param name="write">Writes the value to a generation config.</param>
    /// <param name="isValid">Optional validation involving another config value.</param>
    private void AddGenerationTableCell(
        string rowKey,
        string key,
        string label,
        string description,
        string column,
        int minimum,
        int maximum,
        Func<GameGenerationConfig, int> read,
        Action<GameGenerationConfig, int> write,
        Func<GameGenerationConfig, int, bool> isValid = null
    )
    {
        generationEntries.Add(
            new GenerationEntry
            {
                Category = NewGameSettingsCategory.WorldGeneration,
                Section = currentGenerationSection,
                RowKey = rowKey,
                Key = key,
                Label = label,
                Description = description,
                Column = column,
                Minimum = minimum,
                Maximum = maximum,
                Read = () => read(generationDraft),
                ReadDefault = () => read(generationDefaults),
                Write = value => write(generationDraft, value),
                IsValid = isValid == null ? null : value => isValid(generationDraft, value),
            }
        );
    }

    /// <summary>
    /// Registers one validated integer cell in a faction-modifier table.
    /// </summary>
    /// <param name="rowKey">The stable identity shared by cells in one row.</param>
    /// <param name="key">The stable cell identity.</param>
    /// <param name="label">The visible row label.</param>
    /// <param name="description">The visible behavior description.</param>
    /// <param name="column">The visible faction label.</param>
    /// <param name="minimum">The inclusive minimum value.</param>
    /// <param name="maximum">The inclusive maximum value.</param>
    /// <param name="read">Reads the value from a launch configuration.</param>
    /// <param name="write">Writes the value to a launch configuration.</param>
    private void AddFactionModifierTableCell(
        string rowKey,
        string key,
        string label,
        string description,
        string column,
        int minimum,
        int maximum,
        Func<GameGenerationConfig, int> read,
        Action<GameGenerationConfig, int> write
    )
    {
        generationEntries.Add(
            new GenerationEntry
            {
                Category = NewGameSettingsCategory.FactionModifiers,
                Section = currentGenerationSection,
                RowKey = rowKey,
                Key = key,
                Label = label,
                Description = description,
                Column = column,
                Minimum = minimum,
                Maximum = maximum,
                Read = () => read(generationDraft),
                ReadDefault = () => read(generationDefaults),
                Write = value => write(generationDraft, value),
            }
        );
    }

    /// <summary>
    /// Copies the campaign-editable garrison rules from runtime configuration.
    /// </summary>
    /// <param name="config">The active runtime garrison configuration.</param>
    /// <returns>A detached set of editable campaign rules.</returns>
    private static GarrisonRuleSettings CreateGarrisonRules(GameConfig.GarrisonConfig config)
    {
        if (config == null)
            throw new ArgumentNullException(nameof(config));

        return new GarrisonRuleSettings
        {
            SupportThreshold = config.SupportThreshold,
            SupportDeficitPerRegiment = config.GarrisonDivisor,
            UprisingMultiplier = config.UprisingMultiplier,
        };
    }

    /// <summary>
    /// Adds one modifier and its defaults and initial values to the editable draft.
    /// </summary>
    /// <param name="key">The modifier identity.</param>
    /// <param name="label">The visible modifier name.</param>
    /// <param name="description">The help text.</param>
    /// <param name="allowsFraction">Whether fractional input is accepted.</param>
    /// <param name="minimum">The minimum accepted value.</param>
    /// <param name="minimumExclusive">Whether the minimum itself is rejected.</param>
    /// <param name="maximum">The optional maximum accepted value.</param>
    /// <param name="playerDefault">The authored player default.</param>
    /// <param name="aiDefault">The authored AI default.</param>
    /// <param name="playerValue">The initial player value.</param>
    /// <param name="aiValue">The initial AI value.</param>
    private void Add(
        string key,
        string label,
        string description,
        bool allowsFraction,
        double minimum,
        bool minimumExclusive,
        double? maximum,
        double playerDefault,
        double aiDefault,
        double playerValue,
        double aiValue
    )
    {
        difficultyEntries.Add(
            (
                key,
                currentDifficultySection,
                label,
                description,
                allowsFraction,
                minimum,
                minimumExclusive,
                maximum,
                playerDefault,
                aiDefault
            )
        );
        playerDraft.Add(key, playerValue);
        aiDraft.Add(key, aiValue);
    }

    /// <summary>
    /// Creates a modifier object from one column's draft values.
    /// </summary>
    /// <param name="values">The values keyed by modifier identity.</param>
    /// <returns>The populated difficulty modifiers.</returns>
    private static DifficultyModifiers CreateModifiers(IReadOnlyDictionary<string, double> values)
    {
        return new DifficultyModifiers
        {
            MineOutputPercent = (int)values["mine-output"],
            RefineryOutputPercent = (int)values["refinery-output"],
            MaintenanceCapacityPercent = (int)values["maintenance"],
            ManufacturingSpeedPercent = (int)values["manufacturing-speed"],
            ResearchSpeedPercent = (int)values["research-speed"],
            MissionSuccessChancePoints = (int)values["mission-success"],
            MissionFoilChancePoints = (int)values["mission-foil"],
            MissionExecutionSpeedIncreasePercent = (int)values["mission-speed"],
            DetectionRatingMultiplier = values["detection-rating"],
        };
    }
}
