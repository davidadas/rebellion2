using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Scripting;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Provides the typed game data composed from the selected content pack and scenario.
/// </summary>
public sealed class GameDataCatalog
{
    private readonly IReadOnlyDictionary<string, OfficerTraitDefinition> _officerTraitsByID;

    public GameConfig GameConfig { get; }

    public GameGenerationConfig GenerationConfig { get; }

    public Faction[] Factions { get; }

    public PlanetSector[] PlanetSectors { get; }

    public Building[] Buildings { get; }

    public CapitalShip[] CapitalShips { get; }

    public Starfighter[] Starfighters { get; }

    public Regiment[] Regiments { get; }

    public SpecialForces[] SpecialForces { get; }

    public Officer[] Officers { get; }

    /// <summary>
    /// Includes event definitions for binding template-owned settings. Only Officers seeds the roster.
    /// </summary>
    internal IReadOnlyList<Officer> OfficerDefinitions { get; }

    internal IReadOnlyList<Officer> ArrivalOfficers { get; }

    public OfficerTraitDefinition[] OfficerTraits { get; }

    public GameEvent[] GameEvents { get; }

    public MessageDefinition[] MessageDefinitions { get; }

    public EncyclopediaEntries EncyclopediaEntries { get; }

    public FactionThemes FactionThemes { get; }

    internal FactionThemes CombatAudioThemes { get; }

    /// <summary>
    /// Creates a complete typed game-data catalog.
    /// </summary>
    /// <param name="gameConfig">The runtime game configuration.</param>
    /// <param name="generationConfig">The selected scenario's generation configuration.</param>
    /// <param name="factions">The faction templates.</param>
    /// <param name="planetSectors">The planet-sector templates.</param>
    /// <param name="buildings">The building templates.</param>
    /// <param name="capitalShips">The capital-ship templates.</param>
    /// <param name="starfighters">The starfighter templates.</param>
    /// <param name="regiments">The regiment templates.</param>
    /// <param name="specialForces">The special-forces templates.</param>
    /// <param name="officers">The officer templates.</param>
    /// <param name="gameEvents">The game-event definitions.</param>
    /// <param name="messageDefinitions">The message definitions.</param>
    /// <param name="encyclopediaEntries">The authored encyclopedia entries.</param>
    /// <param name="factionThemes">The neutral and faction presentation themes.</param>
    /// <param name="officerTraits">The content-authored officer trait definitions.</param>
    /// <param name="combatAudioThemes">The authoritative themes used to schedule battle audio.</param>
    public GameDataCatalog(
        GameConfig gameConfig,
        GameGenerationConfig generationConfig,
        Faction[] factions,
        PlanetSector[] planetSectors,
        Building[] buildings,
        CapitalShip[] capitalShips,
        Starfighter[] starfighters,
        Regiment[] regiments,
        SpecialForces[] specialForces,
        Officer[] officers,
        GameEvent[] gameEvents,
        MessageDefinition[] messageDefinitions,
        EncyclopediaEntries encyclopediaEntries,
        FactionThemes factionThemes,
        OfficerTraitDefinition[] officerTraits = null,
        FactionThemes combatAudioThemes = null
    )
    {
        GameConfig = gameConfig ?? throw new ArgumentNullException(nameof(gameConfig));
        GenerationConfig =
            generationConfig ?? throw new ArgumentNullException(nameof(generationConfig));
        Factions = factions ?? throw new ArgumentNullException(nameof(factions));
        PlanetSectors = planetSectors ?? throw new ArgumentNullException(nameof(planetSectors));
        Buildings = buildings ?? throw new ArgumentNullException(nameof(buildings));
        ValidateBuildingCapabilities(Buildings);
        ValidateBuildingUpgrades(Buildings);
        CapitalShips = (
            capitalShips ?? throw new ArgumentNullException(nameof(capitalShips))
        ).ToArray();
        Starfighters = (
            starfighters ?? throw new ArgumentNullException(nameof(starfighters))
        ).ToArray();
        Regiments = regiments ?? throw new ArgumentNullException(nameof(regiments));
        SpecialForces = specialForces ?? throw new ArgumentNullException(nameof(specialForces));
        Officers = officers ?? throw new ArgumentNullException(nameof(officers));
        GameEvents = gameEvents ?? throw new ArgumentNullException(nameof(gameEvents));
        Officer[] arrivals = GameEvents
            .SelectMany(definition => GameAction.EnumerateDefinitions(definition.Actions))
            .OfType<AddOfficerAction>()
            .Select(arrival => arrival.Officer)
            .ToArray();
        ArrivalOfficers = IndexArrivals(Officers, arrivals);
        OfficerDefinitions = Officers.Concat(ArrivalOfficers).ToArray();
        OfficerTraits = officerTraits ?? Array.Empty<OfficerTraitDefinition>();
        _officerTraitsByID = ValidateOfficerTraits(OfficerTraits, OfficerDefinitions);
        foreach (Officer officer in Officers.Concat(arrivals))
            officer.BindTraitDefinitions(_officerTraitsByID);
        MessageDefinitions =
            messageDefinitions ?? throw new ArgumentNullException(nameof(messageDefinitions));
        EncyclopediaEntries =
            encyclopediaEntries ?? throw new ArgumentNullException(nameof(encyclopediaEntries));
        FactionThemes = factionThemes ?? throw new ArgumentNullException(nameof(factionThemes));
        CombatAudioThemes = combatAudioThemes ?? FactionThemes;
        ValidateSpaceCombatContent();
    }

    /// <summary>
    /// Alternative branches can place the same officer at different destinations.
    /// Reload and AI lookup must resolve both identities to one definition.
    /// </summary>
    /// <param name="roster">Officers already defined outside scripted events.</param>
    /// <param name="arrivals">Officer definitions from all event branches.</param>
    /// <returns>One template per distinct scripted officer.</returns>
    private static Officer[] IndexArrivals(Officer[] roster, Officer[] arrivals)
    {
        Dictionary<string, Officer> byType = new(StringComparer.Ordinal);
        HashSet<string> instances = new(roster.Select(o => o?.InstanceID), StringComparer.Ordinal);
        HashSet<string> types = new(roster.Select(o => o?.TypeID), StringComparer.Ordinal);
        foreach (Officer officer in arrivals)
        {
            if (
                officer == null
                || string.IsNullOrWhiteSpace(officer.TypeID)
                || string.IsNullOrWhiteSpace(officer.InstanceID)
            )
                throw new InvalidDataException(
                    $"AddOfficer '{officer?.InstanceID}' requires InstanceID and TypeID."
                );
            if (
                byType.TryGetValue(officer.TypeID, out Officer prior)
                && SameDefinition(prior, officer)
            )
                continue;
            if (!instances.Add(officer.InstanceID) || !types.Add(officer.TypeID))
                throw new InvalidDataException(
                    $"Conflicting AddOfficer definition for '{officer.InstanceID}' (TypeID '{officer.TypeID}')."
                );
            byType.Add(officer.TypeID, officer);
        }
        return byType.Values.ToArray();
    }

    /// <summary>
    /// Compares officer templates including authored settings omitted from saves.
    /// </summary>
    /// <param name="first">The previously indexed officer.</param>
    /// <param name="second">The definition found in another branch.</param>
    /// <returns>True when both definitions can share the same runtime binding.</returns>
    private static bool SameDefinition(Officer first, Officer second)
    {
        // Starting variances, known Jedi status and AI behavior are omitted from saves.
        static string Serialize(object value)
        {
            if (value == null)
                return null;
            using StringWriter writer = new();
            new GameSerializer(value.GetType()).Serialize(writer, value);
            return writer.ToString();
        }
        return first.InstanceID == second.InstanceID
            && first.IsKnownJedi == second.IsKnownJedi
            && first.DiplomacyVariance == second.DiplomacyVariance
            && first.EspionageVariance == second.EspionageVariance
            && first.CombatVariance == second.CombatVariance
            && first.LeadershipVariance == second.LeadershipVariance
            && first.LoyaltyVariance == second.LoyaltyVariance
            && first.ShipResearchVariance == second.ShipResearchVariance
            && first.TroopResearchVariance == second.TroopResearchVariance
            && first.FacilityResearchVariance == second.FacilityResearchVariance
            && Serialize(first.AIBehavior) == Serialize(second.AIBehavior)
            && Serialize(first) == Serialize(second);
    }

    /// <summary>
    /// Verifies component identities, ship-local routes, and effect IDs at the content boundary.
    /// </summary>
    private void ValidateSpaceCombatContent()
    {
        HashSet<string> effectIDs = new(StringComparer.Ordinal);
        SpaceCombatTheme neutral = FactionThemes
            .Find(theme => FactionThemes.IsNeutral(theme.FactionInstanceID))
            ?.SpaceCombat;
        foreach (
            TacticalCombatEffectDefinition effect in neutral?.Effects
                ?? Enumerable.Empty<TacticalCombatEffectDefinition>()
        )
        {
            if (string.IsNullOrWhiteSpace(effect.EffectID) || !effectIDs.Add(effect.EffectID))
                throw new InvalidDataException(
                    $"Space combat effect ID '{effect.EffectID}' is empty or repeated."
                );
            ValidateEffectAssets(effect, $"Space combat effect '{effect.EffectID}'");
        }
        foreach (CapitalShip ship in CapitalShips)
        {
            ValidateShip(ship.TypeID, ship.Model, ship.Components);
            if (ship.Superlaser is { } superlaser)
            {
                string location = $"Ship '{ship.TypeID}' superlaser";
                ValidateSoundPaths(superlaser.FiringSoundPaths, $"{location} firing sound");
                ValidateEffectAssets(superlaser.FiringEffect, $"{location} firing effect");
                if (
                    superlaser.MuzzleOffset is { } point
                    && !(
                        float.IsFinite(point.X)
                        && float.IsFinite(point.Y)
                        && float.IsFinite(point.Z)
                    )
                )
                    throw new InvalidDataException(
                        $"{location} MuzzleOffset must have finite values on all three axes."
                    );
                if (superlaser.Beam is { } beam && (!float.IsFinite(beam.Width) || beam.Width < 0))
                    throw new InvalidDataException(
                        $"{location} needs a finite, nonnegative beam width."
                    );
            }
        }
        foreach (Starfighter fighter in Starfighters)
            ValidateShip(fighter.TypeID, fighter.Model, fighter.Components);

        static void ValidateSoundPaths(List<string> paths, string location)
        {
            if (paths?.Exists(string.IsNullOrWhiteSpace) == true)
                throw new InvalidDataException($"{location} needs a path for every clip.");
        }

        static void ValidateEffectAssets(CombatEffect effect, string location)
        {
            if (effect == null)
                return;
            bool hasFrames = effect.FramePaths is { Count: > 0 };
            bool hasModel = !string.IsNullOrWhiteSpace(effect.ModelPath);
            if (
                hasFrames == hasModel
                || hasFrames && effect.FramePaths.Exists(string.IsNullOrWhiteSpace)
            )
                throw new InvalidDataException(
                    $"{location} needs either sprite frames or a model."
                );
            if (
                effect.DurationSeconds is { } duration
                && (!(duration > 0) || !float.IsFinite(duration))
            )
                throw new InvalidDataException($"{location} has an invalid duration.");
        }

        void ValidateShip(string typeID, ShipModel model, ShipComponentCollection components)
        {
            ValidateEffectAssets(model?.BurningEffect, $"Ship '{typeID}' burning effect");
            ValidateEffectAssets(model?.DestructionEffect, $"Ship '{typeID}' destruction effect");
            if (model?.BreakupModelPaths?.Exists(string.IsNullOrWhiteSpace) == true)
                throw new InvalidDataException(
                    $"Ship '{typeID}' needs a path for every breakup model."
                );

            if (components.Items.FirstOrDefault(component => component is Hardpoint) is { } mount)
                throw new InvalidDataException(
                    $"Ship '{typeID}' hardpoint '{mount.ComponentID}' belongs inside <Components><Hardpoints>."
                );

            HashSet<string> componentIDs = new(StringComparer.Ordinal);
            ValidateComponents(components.EnumerateComponents());

            void ValidateComponents(IEnumerable<ShipComponent> parts)
            {
                HashSet<Type> unnamed = new();
                foreach (ShipComponent component in parts)
                {
                    Type type = component.GetType();
                    bool valid = string.IsNullOrWhiteSpace(component.ComponentID)
                        ? !ShipComponent.RequiresComponentID(type) && unnamed.Add(type)
                        : componentIDs.Add(component.ComponentID);
                    if (!valid)
                        throw new InvalidDataException(
                            $"Ship '{typeID}' has an empty or repeated ComponentID '{component.ComponentID}' on {type.Name}."
                        );
                    ValidateComponent(component);
                }
            }

            void ValidateComponent(ShipComponent component)
            {
                string componentName = string.IsNullOrWhiteSpace(component.ComponentID)
                    ? component.GetType().Name
                    : component.ComponentID;
                if (
                    !double.IsFinite(component.Health)
                    || component.Health <= 0
                    || component.CurrentHealth is double health
                        && (!double.IsFinite(health) || health < 0 || health > component.Health)
                )
                    throw new InvalidDataException(
                        $"Ship '{typeID}' component '{componentName}' has invalid health."
                    );

                ValidateEffectAssets(
                    component.DestructionEffect,
                    $"Ship '{typeID}' component '{componentName}' destruction effect"
                );
                switch (component)
                {
                    case ShieldGenerator generator
                        when generator.Capacity is < 0 || generator.RechargeRate is < 0:
                        throw new InvalidDataException(
                            $"Ship '{typeID}' shield '{componentName}' requires nonnegative capacity and recharge ratings."
                        );
                    case SublightEngine engine:
                        if (engine.ExhaustNozzles != null)
                            foreach (ExhaustNozzle nozzle in engine.ExhaustNozzles)
                                ValidateEffectAssets(
                                    nozzle.Effect,
                                    $"Ship '{typeID}' engine '{componentName}' exhaust effect"
                                );
                        break;
                    case TractorBeam beam when beam.Power < 0 || beam.Range < 0:
                        throw new InvalidDataException(
                            $"Ship '{typeID}' tractor beam '{componentName}' requires nonnegative Power and Range."
                        );
                    case StarfighterBay bay:
                        if (bay.Capacity < 0)
                            throw new InvalidDataException(
                                $"Ship '{typeID}' bay '{componentName}' has a negative capacity."
                            );
                        if (
                            bay.LaunchDelaySeconds is double delay
                            && (!double.IsFinite(delay) || delay < 0)
                        )
                            throw new InvalidDataException(
                                $"Ship '{typeID}' bay '{componentName}' needs a finite, nonnegative launch delay."
                            );
                        ValidateRoutes(
                            componentName,
                            nameof(StarfighterBay.LaunchPaths),
                            bay.LaunchPaths
                        );
                        ValidateRoutes(
                            componentName,
                            nameof(StarfighterBay.RecoveryPaths),
                            bay.RecoveryPaths
                        );
                        break;
                    case DockingPort port:
                        ValidateRoutes(
                            componentName,
                            nameof(DockingPort.ApproachPaths),
                            port.ApproachPaths
                        );
                        break;
                    case Hardpoint { Banks: { } banks } mount:
                        var bankIDs = new HashSet<string>(StringComparer.Ordinal);
                        foreach (WeaponBank bank in banks)
                        {
                            if (string.IsNullOrWhiteSpace(bank.BankID) || !bankIDs.Add(bank.BankID))
                                throw new InvalidDataException(
                                    $"Ship '{typeID}' hardpoint '{componentName}' has an empty or repeated BankID '{bank.BankID}'."
                                );
                            string address =
                                $"Ship '{typeID}' hardpoint '{componentName}' bank '{bank.BankID}'";
                            if (bank.FiringSequence is { } sequence)
                            {
                                if (bank.ShotsPerVolley.HasValue)
                                    throw new InvalidDataException(
                                        $"{address} must author either FiringSequence or ShotsPerVolley."
                                    );
                                if (sequence.Count == 0)
                                    throw new InvalidDataException(
                                        $"{address} needs at least one step in FiringSequence."
                                    );
                                foreach (WeaponFireStep step in sequence)
                                    if (
                                        step?.Muzzles is not { Count: > 0 } muzzles
                                        || muzzles.Distinct(StringComparer.Ordinal).Count()
                                            != muzzles.Count
                                        || muzzles.Any(muzzle =>
                                            string.IsNullOrWhiteSpace(muzzle)
                                            || mount.Muzzles?.Contains(
                                                muzzle,
                                                StringComparer.Ordinal
                                            ) != true
                                        )
                                    )
                                        throw new InvalidDataException(
                                            $"{address} has a firing step with missing, repeated, or undeclared muzzles."
                                        );
                            }
                            if (!double.IsFinite(bank.Range) || bank.Range < 0)
                                throw new InvalidDataException(
                                    $"{address} needs a finite, nonnegative Range."
                                );
                            if (
                                !float.IsFinite(bank.FireIntervalSeconds)
                                || bank.FireIntervalSeconds < 0
                            )
                                throw new InvalidDataException(
                                    $"{address} needs a finite, nonnegative FireIntervalSeconds."
                                );
                            if (!double.IsFinite(bank.VolleyDamage) || bank.VolleyDamage < 0)
                                throw new InvalidDataException(
                                    $"{address} needs finite, nonnegative projectile damage."
                                );
                            if (
                                bank.MinCooldownSeconds is double lower
                                    && (!double.IsFinite(lower) || lower < 0)
                                || bank.MaxCooldownSeconds is double upper
                                    && (!double.IsFinite(upper) || upper < 0)
                            )
                                throw new InvalidDataException(
                                    $"{address} needs finite, nonnegative RandomCooldownSeconds bounds."
                                );
                            if (
                                bank.RandomCooldownSeconds is { Min: double min, Max: double max }
                                && min > max
                            )
                                throw new InvalidDataException(
                                    $"{address} requires RandomCooldownSeconds Min to be at most Max."
                                );
                            ValidateSoundPaths(bank.FiringSoundPaths, $"{address} firing sound");
                            if (bank.Projectile is { } projectile)
                            {
                                ValidateSoundPaths(
                                    projectile.ShieldImpactSoundPaths,
                                    $"{address} shield impact sound"
                                );
                                ValidateSoundPaths(
                                    projectile.HullImpactSoundPaths,
                                    $"{address} hull impact sound"
                                );
                                ValidateEffectAssets(
                                    projectile.TrailEffect,
                                    $"{address} trail effect"
                                );
                                ValidateEffectAssets(
                                    projectile.ShieldImpactEffect,
                                    $"{address} shield impact effect"
                                );
                                ValidateEffectAssets(
                                    projectile.HullImpactEffect,
                                    $"{address} hull impact effect"
                                );
                            }
                        }
                        break;
                }
            }

            void ValidateRoutes(string componentName, string member, List<FlightPath> routes)
            {
                if (routes == null)
                    return;
                HashSet<string> names = new(StringComparer.Ordinal);
                foreach (FlightPath route in routes)
                {
                    if (
                        (route.Name != null && string.IsNullOrWhiteSpace(route.Name))
                        || !names.Add(route.Name)
                    )
                        throw new InvalidDataException(
                            $"Ship '{typeID}' component '{componentName}' has an empty or repeated path name '{route.Name}' in {member}."
                        );
                    if (route.Waypoints is not { Count: > 0 })
                        throw new InvalidDataException(
                            $"Ship '{typeID}' component '{componentName}' path '{route.Name}' in {member} needs a waypoint."
                        );
                }
            }
        }
    }

    /// <summary>
    /// Binds model assets from the selected ship templates.
    /// </summary>
    /// <param name="ships">The loaded campaign ships and battle copies.</param>
    internal void BindCapitalShipContent(IEnumerable<CapitalShip> ships)
    {
        Dictionary<string, CapitalShip> templates = CapitalShips
            .Where(ship => !string.IsNullOrWhiteSpace(ship.TypeID))
            .GroupBy(ship => ship.TypeID, StringComparer.Ordinal)
            .ToDictionary(
                designs => designs.Key,
                designs => designs.First(),
                StringComparer.Ordinal
            );
        foreach (CapitalShip ship in ships)
        {
            if (!templates.TryGetValue(ship.TypeID ?? string.Empty, out CapitalShip template))
                continue;

            ship.Model ??= template.Model?.CreateCopy();
        }
    }

    /// <summary>
    /// Binds template artwork to loaded campaign and battle squadrons.
    /// </summary>
    /// <param name="fighters">The loaded campaign and battle squadrons.</param>
    internal void BindStarfighterContent(IEnumerable<Starfighter> fighters)
    {
        Dictionary<string, Starfighter> templates = Starfighters
            .Where(fighter => !string.IsNullOrWhiteSpace(fighter.TypeID))
            .GroupBy(fighter => fighter.TypeID, StringComparer.Ordinal)
            .ToDictionary(
                designs => designs.Key,
                designs => designs.First(),
                StringComparer.Ordinal
            );
        foreach (Starfighter fighter in fighters)
        {
            if (!templates.TryGetValue(fighter.TypeID ?? string.Empty, out Starfighter template))
                continue;

            fighter.Model ??= template.Model?.CreateCopy();
        }
    }

    /// <summary>
    /// Selects catalog-owned event definitions for the campaign's enabled categories and dependencies.
    /// </summary>
    /// <param name="generationConfig">The campaign's resolved generation settings.</param>
    /// <returns>A campaign-owned array of shared, read-only definitions in authored order.</returns>
    internal GameEvent[] CreateGameEvents(GameGenerationConfig generationConfig)
    {
        if (generationConfig == null)
            throw new ArgumentNullException(nameof(generationConfig));

        HashSet<string> authoredEventIDs = new(
            GameEvents.Select(gameEvent => gameEvent.InstanceID),
            StringComparer.Ordinal
        );
        List<GameEvent> retained = GameEvents
            .Where(gameEvent => generationConfig.IsEventCategoryEnabled(gameEvent.Category))
            .ToList();
        HashSet<string> retainedEventIDs = new(
            retained.Select(gameEvent => gameEvent.InstanceID),
            StringComparer.Ordinal
        );

        bool removedDependency;
        do
        {
            GameEvent[] dependents = retained
                .Where(gameEvent =>
                    GetEventDependencies(gameEvent)
                        .Any(dependencyID =>
                            authoredEventIDs.Contains(dependencyID)
                            && !retainedEventIDs.Contains(dependencyID)
                        )
                )
                .ToArray();
            removedDependency = dependents.Length > 0;
            foreach (GameEvent dependent in dependents)
            {
                retained.Remove(dependent);
                retainedEventIDs.Remove(dependent.InstanceID);
            }
        } while (removedDependency);

        return retained.ToArray();
    }

    /// <summary>
    /// Validates trait definitions and authored officer references, then indexes the definitions.
    /// </summary>
    /// <param name="traits">The trait definitions to validate.</param>
    /// <param name="officers">The officer templates that reference those definitions.</param>
    /// <returns>The validated definitions indexed by identifier.</returns>
    internal static IReadOnlyDictionary<string, OfficerTraitDefinition> ValidateOfficerTraits(
        IReadOnlyCollection<OfficerTraitDefinition> traits,
        IReadOnlyCollection<Officer> officers
    )
    {
        if (traits == null)
            throw new ArgumentNullException(nameof(traits));
        if (officers == null)
            throw new ArgumentNullException(nameof(officers));

        Dictionary<string, OfficerTraitDefinition> traitsByID = new Dictionary<
            string,
            OfficerTraitDefinition
        >(StringComparer.Ordinal);
        foreach (OfficerTraitDefinition trait in traits)
        {
            if (trait == null || string.IsNullOrWhiteSpace(trait.ID))
                throw new InvalidDataException("Every officer trait requires an ID.");
            if (!traitsByID.TryAdd(trait.ID, trait))
                throw new InvalidDataException($"Duplicate officer trait ID '{trait.ID}'.");
            foreach (OfficerTraitModifier modifier in trait.Modifiers)
            {
                if (
                    modifier == null
                    || modifier.Stat == OfficerTraitStat.None
                    || !Enum.IsDefined(typeof(OfficerTraitStat), modifier.Stat)
                    || !Enum.IsDefined(typeof(OfficerTraitModifierScope), modifier.Scope)
                    || modifier.Stat != OfficerTraitStat.PersonnelTravelTime
                        && modifier.Scope != OfficerTraitModifierScope.Self
                    || (!modifier.Amount.HasValue && !modifier.Percent.HasValue)
                )
                    throw new InvalidDataException(
                        $"Officer trait '{trait.ID}' requires a valid stat and an amount or percentage for each modifier."
                    );
            }
        }

        foreach (Officer officer in officers)
        {
            if (officer == null)
                throw new InvalidDataException("Officer templates cannot contain null entries.");
            HashSet<string> discoveredTraits = new HashSet<string>(StringComparer.Ordinal);
            foreach (string traitID in officer.Traits ?? new List<string>())
            {
                if (!traitsByID.ContainsKey(traitID))
                    throw new InvalidDataException(
                        $"Officer '{officer.InstanceID}' references missing trait '{traitID}'."
                    );
                if (!discoveredTraits.Add(traitID))
                    throw new InvalidDataException(
                        $"Officer '{officer.InstanceID}' contains duplicate trait '{traitID}'."
                    );
            }
        }

        return traitsByID;
    }

    /// <summary>
    /// Connects runtime officers to the catalog's trait definitions and template-owned officer rules.
    /// </summary>
    /// <param name="officers">The runtime officers to bind.</param>
    internal void BindOfficerDefinitions(IEnumerable<Officer> officers)
    {
        Dictionary<string, Officer> templatesByTypeID = new(StringComparer.Ordinal);
        foreach (Officer template in OfficerDefinitions)
            if (!string.IsNullOrEmpty(template.TypeID))
                templatesByTypeID.Add(template.TypeID, template);

        foreach (Officer officer in officers ?? throw new ArgumentNullException(nameof(officers)))
        {
            HashSet<(string TraitID, string SourceID)> discoveredGrants =
                new HashSet<(string TraitID, string SourceID)>();
            foreach (
                OfficerTraitGrant grant in officer.TraitGrants ?? new List<OfficerTraitGrant>()
            )
            {
                if (grant == null || !_officerTraitsByID.ContainsKey(grant.TraitID))
                    throw new InvalidDataException(
                        $"Officer '{officer.InstanceID}' contains an invalid trait grant."
                    );
                if (string.IsNullOrWhiteSpace(grant.SourceID))
                    throw new InvalidDataException(
                        $"Officer '{officer.InstanceID}' contains a trait grant without a source."
                    );
                if (!discoveredGrants.Add((grant.TraitID, grant.SourceID)))
                    throw new InvalidDataException(
                        $"Officer '{officer.InstanceID}' contains a duplicate trait grant."
                    );
            }
            officer.BindTraitDefinitions(_officerTraitsByID);
            if (
                !string.IsNullOrEmpty(officer.TypeID)
                && templatesByTypeID.TryGetValue(officer.TypeID, out Officer template)
            )
            {
                // Older saves predate the receiving faction field.
                if (officer.ArrivalFactionInstanceID == null && ArrivalOfficers.Contains(template))
                    officer.ArrivalFactionInstanceID = template.OwnerInstanceID;
                officer.BindLoyaltyProtection(template.CanBetray);
                officer.RosterOrder = template.RosterOrder;
                officer.JediProbability = template.JediProbability;
                officer.JediLevel = template.JediLevel;
                officer.JediLevelVariance = template.JediLevelVariance;
                officer.IsKnownJedi = template.IsKnownJedi;
                officer.IsJediTrainer = template.IsJediTrainer;
                officer.GrowsForceOnMission = template.GrowsForceOnMission;
                officer.ForceDiscoveryConditionals = new(template.ForceDiscoveryConditionals);
            }
        }
    }

    /// <summary>
    /// Validates that each building category declares only supported capabilities.
    /// </summary>
    /// <param name="buildings">The building templates to validate.</param>
    internal static void ValidateBuildingCapabilities(IReadOnlyCollection<Building> buildings)
    {
        if (buildings == null)
            throw new ArgumentNullException(nameof(buildings));

        foreach (Building building in buildings)
        {
            if (building == null)
                throw new InvalidDataException("Building templates cannot contain null entries.");
            if (!Enum.IsDefined(typeof(BuildingType), building.BuildingType))
                throw new InvalidDataException(
                    $"Building '{building.TypeID}' declares unsupported building type '{building.BuildingType}'."
                );

            ManufacturingType expectedProductionType = Building.GetRequiredProductionType(
                building.BuildingType
            );
            if (building.ProductionType != expectedProductionType)
                throw new InvalidDataException(
                    $"Building '{building.TypeID}' with type '{building.BuildingType}' requires production type '{expectedProductionType}', but declares '{building.ProductionType}'."
                );
            if (building.WeaponStrength != 0)
                throw new InvalidDataException(
                    $"Building '{building.TypeID}' declares unsupported weapon strength. Defense weapons use weapon power."
                );
        }
    }

    /// <summary>
    /// Validates authored building upgrade references and rejects cyclic upgrade paths.
    /// </summary>
    /// <param name="buildings">The building templates to validate.</param>
    internal static void ValidateBuildingUpgrades(IReadOnlyCollection<Building> buildings)
    {
        if (buildings == null)
            throw new ArgumentNullException(nameof(buildings));

        Dictionary<string, Building> buildingsByTypeID = new Dictionary<string, Building>(
            StringComparer.Ordinal
        );
        foreach (Building building in buildings)
        {
            if (building == null || string.IsNullOrWhiteSpace(building.TypeID))
                throw new InvalidDataException("Every building requires a TypeID.");
            if (!buildingsByTypeID.TryAdd(building.TypeID, building))
                throw new InvalidDataException($"Duplicate building TypeID '{building.TypeID}'.");
        }

        foreach (Building building in buildings)
        {
            HashSet<string> discoveredUpgrades = new HashSet<string>(StringComparer.Ordinal);
            foreach (string upgradeTypeID in building.Upgrades ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(upgradeTypeID))
                    throw new InvalidDataException(
                        $"Building '{building.TypeID}' contains a blank upgrade TypeID."
                    );
                if (!buildingsByTypeID.ContainsKey(upgradeTypeID))
                    throw new InvalidDataException(
                        $"Building '{building.TypeID}' references missing upgrade '{upgradeTypeID}'."
                    );
                if (upgradeTypeID == building.TypeID)
                    throw new InvalidDataException(
                        $"Building '{building.TypeID}' cannot upgrade to itself."
                    );
                if (!discoveredUpgrades.Add(upgradeTypeID))
                    throw new InvalidDataException(
                        $"Building '{building.TypeID}' contains duplicate upgrade '{upgradeTypeID}'."
                    );
            }
        }

        HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> activePath = new HashSet<string>(StringComparer.Ordinal);
        foreach (Building building in buildings)
            ValidateBuildingUpgradePath(building, buildingsByTypeID, visited, activePath);
    }

    /// <summary>
    /// Enumerates the event identifiers required by one authored schedule.
    /// </summary>
    /// <param name="gameEvent">The event whose schedule is inspected.</param>
    /// <returns>The schedule's prerequisite event identifiers.</returns>
    private static IEnumerable<string> GetEventDependencies(GameEvent gameEvent)
    {
        if (gameEvent.Schedule?.After != null)
        {
            yield return gameEvent.Schedule.After.EventInstanceID;
            yield break;
        }

        AfterEvents dependencies = gameEvent.Schedule?.AfterAll ?? gameEvent.Schedule?.AfterAny;
        if (dependencies == null)
            yield break;

        foreach (EventDependency dependency in dependencies.Events)
            yield return dependency.EventInstanceID;
    }

    /// <summary>
    /// Validates one building upgrade path using depth-first graph traversal.
    /// </summary>
    /// <param name="building">The building whose upgrade path is being traversed.</param>
    /// <param name="buildingsByTypeID">The building templates indexed by type identifier.</param>
    /// <param name="visited">The building types whose complete paths have been validated.</param>
    /// <param name="activePath">The building types in the current traversal path.</param>
    private static void ValidateBuildingUpgradePath(
        Building building,
        IReadOnlyDictionary<string, Building> buildingsByTypeID,
        ISet<string> visited,
        ISet<string> activePath
    )
    {
        if (visited.Contains(building.TypeID))
            return;
        if (!activePath.Add(building.TypeID))
            throw new InvalidDataException(
                $"Building upgrade paths contain a cycle at '{building.TypeID}'."
            );

        foreach (string upgradeTypeID in building.Upgrades ?? new List<string>())
            ValidateBuildingUpgradePath(
                buildingsByTypeID[upgradeTypeID],
                buildingsByTypeID,
                visited,
                activePath
            );

        activePath.Remove(building.TypeID);
        visited.Add(building.TypeID);
    }
}
