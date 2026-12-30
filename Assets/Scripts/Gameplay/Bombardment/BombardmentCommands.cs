using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves orbital bombardment against planets.
    /// </summary>
    public class BombardmentCommands : IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly BombardmentQueries _queries;
        private readonly IRandomNumberProvider _provider;
        private readonly PersonnelCommands _personnelCommands;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;

        /// <summary>
        /// Raised after an immediate bombardment command produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates bombardment commands.
        /// </summary>
        /// <param name="game">Active game state.</param>
        /// <param name="provider">Random-number provider used by bombardment resolution.</param>
        /// <param name="queries">Bombardment eligibility and strength rules.</param>
        /// <param name="personnelCommands">Personnel lifecycle commands.</param>
        /// <param name="blockadeTransitionResolver">Resolves blockade changes after bombardment.</param>
        public BombardmentCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            BombardmentQueries queries,
            PersonnelCommands personnelCommands = null,
            BlockadeTransitionResolver blockadeTransitionResolver = null
        )
        {
            _game = game;
            _provider = provider;
            _personnelCommands =
                personnelCommands ?? new PersonnelCommands(game, new PersonnelQueries(game));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _blockadeTransitionResolver =
                blockadeTransitionResolver ?? new BlockadeTransitionResolver(game);
        }

        /// <summary>
        /// Executes a validated orbital bombardment command and publishes its results.
        /// </summary>
        /// <param name="attackingFleets">The attacking fleets.</param>
        /// <param name="targetPlanet">The bombardment target planet.</param>
        /// <param name="type">The bombardment target profile.</param>
        /// <param name="result">The completed combat result, or null when the order was rejected.</param>
        /// <returns>True when combat was resolved, regardless of the attacker's success.</returns>
        public bool TryBombardPlanet(
            IReadOnlyList<Fleet> attackingFleets,
            Planet targetPlanet,
            BombardmentType type,
            out BombardmentResult result
        )
        {
            result = null;
            List<Fleet> requestedFleets =
                attackingFleets?.Where(fleet => fleet != null).ToList() ?? new List<Fleet>();
            if (
                !_queries.TryResolveCommand(
                    requestedFleets,
                    targetPlanet,
                    type,
                    out List<Fleet> fleets,
                    out Planet liveTarget
                )
            )
                return false;

            targetPlanet = liveTarget;
            bool wasBlockaded = BlockadeQueries.IsBlockaded(_game, targetPlanet);
            result = new BombardmentResult
            {
                Planet = targetPlanet,
                Type = type,
                Tick = _game.CurrentTick,
            };

            string attackerId = fleets[0].GetOwnerInstanceID();
            string defenderId = targetPlanet.GetOwnerInstanceID();
            result.AttackingFaction = _game.GetFactionByOwnerInstanceID(attackerId);
            result.AttackerOwnerInstanceID = attackerId;
            result.DefenderOwnerInstanceID = defenderId;
            result.AttackingUnits.AddRange(CombatUnitSnapshot.CaptureFleetUnits(fleets));
            result.DefendingUnits.AddRange(
                CombatUnitSnapshot.CapturePlanetUnits(targetPlanet, defenderId)
            );

            SetBombardmentCombatState(fleets, targetPlanet, true);
            try
            {
                CapitalShip planetDestroyer =
                    type == BombardmentType.DestroyPlanet
                        ? BombardmentQueries
                            .GetActiveCapitalShips(fleets)
                            .FirstOrDefault(ship => ship.CanDestroyPlanets)
                        : null;
                bool destroysPlanet = planetDestroyer != null;
                if (destroysPlanet)
                {
                    result.PlanetDestroyerTypeID = planetDestroyer.TypeID;
                    DestroyPlanet(targetPlanet, planetDestroyer, result);
                }

                ResolveBombardmentDefenseFire(fleets, targetPlanet, result);
                if (!destroysPlanet && BombardmentQueries.GetActiveCapitalShips(fleets).Any())
                {
                    result.BombardmentStrength = BombardmentQueries.GetBombardmentStrength(
                        fleets,
                        _game.Config.Combat.Bombardment
                    );
                    result.ShieldStrength = BombardmentQueries.GetBombardmentShieldStrength(
                        targetPlanet
                    );
                    result.StrikeAttempts = Math.Max(
                        0,
                        result.BombardmentStrength - result.ShieldStrength
                    );

                    ResolveStrikes(result);
                }

                if (result.DestroyedRegiments.Count > 0)
                {
                    result.Events.Add(
                        new PlanetGarrisonChangedResult
                        {
                            Planet = targetPlanet,
                            Tick = _game.CurrentTick,
                        }
                    );
                }
            }
            finally
            {
                RecordUnitOutcomes(result);
                SetBombardmentCombatState(fleets, targetPlanet, false);
            }

            BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                targetPlanet,
                wasBlockaded
            );
            if (blockade != null)
                result.Events.Add(blockade);

            List<GameResult> results = new List<GameResult> { result };
            results.AddRange(result.Events);

            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Executes bombardment and returns a detached report limited to the supplied visible state.
        /// </summary>
        /// <param name="attackingFleets">The attacking fleet snapshots.</param>
        /// <param name="targetPlanet">The visible target planet snapshot.</param>
        /// <param name="type">The bombardment target profile.</param>
        /// <param name="perspectiveOwnerInstanceId">The faction receiving the report.</param>
        /// <returns>The faction-visible report, or null when bombardment cannot execute.</returns>
        internal CombatReport BombardPlanetWithReport(
            IReadOnlyList<Fleet> attackingFleets,
            Planet targetPlanet,
            BombardmentType type,
            string perspectiveOwnerInstanceId
        )
        {
            HashSet<string> visibleUnitIds = CombatReport.CaptureVisibleUnitInstanceIDs(
                (attackingFleets ?? Array.Empty<Fleet>()).Cast<ISceneNode>().Append(targetPlanet)
            );
            if (
                !TryBombardPlanet(attackingFleets, targetPlanet, type, out BombardmentResult result)
            )
                return null;
            return result?.AttackerOwnerInstanceID == perspectiveOwnerInstanceId
                ? CombatReport.CaptureVisible(result, perspectiveOwnerInstanceId, visibleUnitIds)
                : null;
        }

        /// <summary>
        /// Records which captured units were damaged or destroyed by bombardment.
        /// </summary>
        /// <param name="result">The completed bombardment result.</param>
        private static void RecordUnitOutcomes(BombardmentResult result)
        {
            IEnumerable<ISceneNode> losses = result
                .Events.OfType<GameObjectDestroyedResult>()
                .Select(destruction => destruction.DestroyedObject)
                .OfType<ISceneNode>();
            CombatUnitSnapshot.RecordOutcomes(
                result.AttackingUnits,
                result.AttackerShipDamage.Select(damage => damage.Ship),
                losses
            );
            CombatUnitSnapshot.RecordOutcomes(
                result.DefendingUnits,
                null,
                losses
                    .Concat(result.DestroyedBuildings)
                    .Concat(result.DestroyedRegiments)
                    .Concat(
                        result
                            .Events.OfType<OfficerKilledResult>()
                            .Select(killed => (ISceneNode)killed.TargetOfficer)
                    )
            );
        }

        /// <summary>
        /// Sets the combat state for the attacking fleets and fleets stationed at the planet.
        /// </summary>
        /// <param name="attackers">Fleets performing the bombardment.</param>
        /// <param name="planet">Planet where the bombardment is occurring.</param>
        /// <param name="isInCombat">Whether the affected fleets are in combat.</param>
        private static void SetBombardmentCombatState(
            List<Fleet> attackers,
            Planet planet,
            bool isInCombat
        )
        {
            foreach (Fleet fleet in attackers)
                fleet.SetCombatState(isInCombat);

            foreach (Fleet fleet in planet.GetChildren<Fleet>())
                fleet.SetCombatState(isInCombat);
        }

        /// <summary>
        /// Resolves planetary defense-facility fire against the attacking capital ships.
        /// </summary>
        /// <param name="attackingFleets">Fleets exposed to defense fire.</param>
        /// <param name="planet">Planet containing the defending facilities.</param>
        /// <param name="result">Bombardment result receiving ship damage and destruction.</param>
        private void ResolveBombardmentDefenseFire(
            List<Fleet> attackingFleets,
            Planet planet,
            BombardmentResult result
        )
        {
            List<CapitalShip> targets = BombardmentQueries.GetActiveCapitalShips(attackingFleets);
            if (targets.Count == 0)
                return;

            int multiplier = BombardmentQueries.GetDefenseFireMultiplier(
                planet,
                _game.Config.Combat.Bombardment
            );
            Dictionary<CapitalShip, int> remainingShields = targets.ToDictionary(
                ship => ship,
                BombardmentQueries.GetEffectiveShieldStrength
            );
            Dictionary<CapitalShip, int> hullDamage = targets.ToDictionary(ship => ship, _ => 0);

            IEnumerable<Building> facilities = BombardmentQueries
                .GetActiveDefenseWeapons(planet)
                .OrderBy(facility =>
                    facility.DefenseWeaponEffect == DefenseWeaponEffect.ShieldDamage ? 0 : 1
                );

            foreach (Building facility in facilities)
            {
                CapitalShip target = targets[_provider.NextInt(0, targets.Count)];
                int damage = facility.WeaponPower * multiplier;
                int absorbed = Math.Min(remainingShields[target], damage);
                remainingShields[target] -= absorbed;
                result.DefenseFireAbsorbedByShields = (int)
                    Math.Min(int.MaxValue, (long)result.DefenseFireAbsorbedByShields + absorbed);

                if (facility.DefenseWeaponEffect == DefenseWeaponEffect.HullDamage)
                    hullDamage[target] += damage - absorbed;
            }

            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations = null;
            foreach (CapitalShip ship in targets)
            {
                int damage = hullDamage[ship];
                if (damage <= 0)
                    continue;

                bool hadHullDamage = ship.HasHullDamage;
                int hullBefore = ship.CurrentHullStrength;
                ship.CurrentHullStrength = Math.Max(0, hullBefore - damage);
                ComponentDamageResult[] componentDamage =
                    ship.CurrentHullStrength > 0
                        ? ApplyBombardmentComponentDamage(ship, damage)
                        : null;
                result.AttackerShipDamage.Add(
                    new ShipDamageResult
                    {
                        Ship = ship,
                        HullBefore = hullBefore,
                        HullAfter = ship.CurrentHullStrength,
                        ComponentDamage = componentDamage,
                    }
                );

                if (ship.CurrentHullStrength > 0)
                {
                    if (!hadHullDamage && ship.HasHullDamage)
                    {
                        shipyardLocations ??= RecoveryLocationRules.BuildShipyardIndex(_game);
                        ship.ScheduleRepair(
                            _game.CurrentTick,
                            ShipRecoveryRules.GetRepairInterval(_game, ship, shipyardLocations)
                        );
                    }
                    continue;
                }

                result.DestroyedCapitalShips.Add(ship);
                RecordDestroyedEmbarkedCombatUnits(ship, planet, result.Events);
                _game.DeleteNode(ship);
                result.Events.Add(
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = ship,
                        Context = planet,
                        Reason = UnitDestructionReason.Combat,
                        Tick = _game.CurrentTick,
                    }
                );
                GameLogger.Log($"Ship destroyed: {ship.GetDisplayName()}");
            }
        }

        /// <summary>
        /// Applies the system-damage roll produced by nonlethal planetary defense fire.
        /// </summary>
        /// <param name="ship">The surviving ship receiving the damage.</param>
        /// <param name="hullDamage">The hull damage delivered by the defense weapons.</param>
        /// <returns>The changed installed-component states, or null when no system changed.</returns>
        private ComponentDamageResult[] ApplyBombardmentComponentDamage(
            CapitalShip ship,
            int hullDamage
        )
        {
            int hullBefore = hullDamage + ship.CurrentHullStrength;
            int damagePercent = hullBefore > 0 ? (int)((long)100 * hullDamage / hullBefore) : 0;
            if (_provider.NextInt(0, 50) + damagePercent < 50)
                return null;

            ship.Components.AssignMissingComponentIDs();
            ShipComponent[] parts = ship.Components.EnumerateComponents().ToArray();
            double?[] previousHealth = parts.Select(part => part.CurrentHealth).ToArray();
            var damage = new SpaceCombatComponentDamage(ship.Components, detached: false);
            int outcome = _provider.NextInt(0, 50);
            if (outcome < 16)
                damage.ApplySystemHit(TacticalShipSystem.Shields);
            else if (outcome < 31)
                damage.ApplySystemHit(TacticalShipSystem.Weapons);
            else if (outcome < 41)
                damage.ApplySystemHit(TacticalShipSystem.TractorBeam);
            else if (outcome < 46)
                damage.ApplySystemHit(TacticalShipSystem.Engines);
            else
                damage.DisableNextDrive();

            List<ComponentDamageResult> changes = null;
            for (int index = 0; index < parts.Length; index++)
            {
                ShipComponent part = parts[index];
                if (part.CurrentHealth == previousHealth[index])
                    continue;
                (changes ??= new()).Add(
                    new ComponentDamageResult
                    {
                        ComponentID = part.ComponentID,
                        CurrentHealth = part.CurrentHealth ?? part.Health,
                    }
                );
            }
            return changes?.ToArray();
        }

        /// <summary>
        /// Records embarked starfighters, regiments, and special-forces units that are destroyed
        /// with a carrier by planetary defense fire. Officers remain eligible for
        /// post-destruction relocation.
        /// </summary>
        /// <param name="ship">The carrier about to be destroyed.</param>
        /// <param name="planet">The planet where the destruction occurred.</param>
        /// <param name="events">The event collection receiving destruction facts.</param>
        private void RecordDestroyedEmbarkedCombatUnits(
            CapitalShip ship,
            Planet planet,
            ICollection<GameResult> events
        )
        {
            IEnumerable<IMovable> destroyedUnits = ship.GetEmbarkedUnits<Starfighter>(
                    includeDisabled: true
                )
                .Cast<IMovable>()
                .Concat(ship.GetEmbarkedUnits<Regiment>(includeDisabled: true))
                .Concat(ship.GetEmbarkedUnits<SpecialForces>(includeDisabled: true));
            foreach (IGameEntity unit in destroyedUnits)
            {
                events.Add(
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = unit,
                        Context = planet,
                        Reason = UnitDestructionReason.Combat,
                        Tick = _game.CurrentTick,
                    }
                );
            }
        }

        /// <summary>
        /// Resolves the available bombardment strike attempts against eligible targets.
        /// </summary>
        /// <param name="result">The bombardment in progress.</param>
        private void ResolveStrikes(BombardmentResult result)
        {
            Planet planet = result.Planet;
            if (result.Type == BombardmentType.Military && result.StrikeAttempts > 0)
            {
                int militaryTargetCount = BuildTargets(result).Count;
                if (_provider.NextInt(0, militaryTargetCount + 1) == 0)
                    TryStrikeCivilianTarget(planet, result);
            }

            for (int attempt = 0; attempt < result.StrikeAttempts; attempt++)
            {
                List<BombardmentTarget> targets = BuildTargets(result);
                if (targets.Count == 0)
                    break;

                BombardmentTarget target = targets[_provider.NextInt(0, targets.Count)];
                if (!RollStrike(target.Resistance))
                    continue;

                ApplyStrike(planet, target, result);
            }
        }

        /// <summary>
        /// Attempts one collateral strike against a civilian target.
        /// </summary>
        /// <param name="planet">Planet containing potential targets.</param>
        /// <param name="result">Bombardment result receiving a successful strike.</param>
        private void TryStrikeCivilianTarget(Planet planet, BombardmentResult result)
        {
            List<BombardmentTarget> targets = BuildCivilianTargets(planet);
            if (targets.Count == 0)
                return;

            BombardmentTarget target = targets[_provider.NextInt(0, targets.Count)];
            if (!RollStrike(target.Resistance))
                return;

            ApplyStrike(planet, target, result);
        }

        /// <summary>
        /// Builds the currently eligible target list for a bombardment mode.
        /// </summary>
        /// <param name="result">The bombardment in progress.</param>
        /// <returns>The ordered list of eligible targets.</returns>
        private List<BombardmentTarget> BuildTargets(BombardmentResult result)
        {
            Planet planet = result.Planet;
            BombardmentType type = result.Type;
            List<BombardmentTarget> targets = new List<BombardmentTarget>();
            if (
                type
                is BombardmentType.Military
                    or BombardmentType.General
                    or BombardmentType.DestroyPlanet
            )
            {
                targets.AddRange(BuildMilitaryTargets(result));
            }

            if (
                type
                is BombardmentType.Civilian
                    or BombardmentType.General
                    or BombardmentType.DestroyPlanet
            )
            {
                targets.AddRange(BuildCivilianTargets(planet));
            }

            if (type is BombardmentType.General or BombardmentType.DestroyPlanet)
                AddResourceTargets(planet, targets);

            return targets;
        }

        /// <summary>
        /// Builds the active military targets on a planet.
        /// </summary>
        /// <param name="result">The bombardment in progress.</param>
        /// <returns>Defending regiments, defense facilities, and an eligible headquarters.</returns>
        private List<BombardmentTarget> BuildMilitaryTargets(BombardmentResult result)
        {
            Planet planet = result.Planet;
            string defenderId = result.DefenderOwnerInstanceID;
            List<BombardmentTarget> targets = planet
                .GetAllRegiments()
                .Where(regiment =>
                    regiment.IsAtAssignedContainer() && regiment.GetOwnerInstanceID() == defenderId
                )
                .Select(regiment => new BombardmentTarget
                {
                    Type = BombardmentTargetType.Regiment,
                    Entity = regiment,
                    Resistance = regiment.BombardmentDefense,
                })
                .ToList();

            targets.AddRange(
                planet
                    .GetAllBuildings()
                    .Where(building =>
                        building.IsAtAssignedContainer()
                        && BombardmentQueries.IsBombardmentDefenseFacility(building)
                    )
                    .Select(building => new BombardmentTarget
                    {
                        Type = BombardmentTargetType.Building,
                        Entity = building,
                        Resistance = building.Bombardment,
                    })
            );

            if (
                !result.HeadquartersDestroyed
                && TryGetHeadquartersTarget(planet, defenderId, out Building headquarters)
            )
            {
                targets.Add(
                    new BombardmentTarget
                    {
                        Type = BombardmentTargetType.Headquarters,
                        Entity = headquarters,
                        Resistance = _game.Config.Combat.Bombardment.HeadquartersResistance,
                    }
                );
            }

            return targets;
        }

        /// <summary>
        /// Builds the active civilian facility targets on a planet.
        /// </summary>
        /// <param name="planet">Planet containing potential targets.</param>
        /// <returns>The eligible civilian facilities.</returns>
        private static List<BombardmentTarget> BuildCivilianTargets(Planet planet)
        {
            return planet
                .GetAllBuildings()
                .Where(building =>
                    building.IsAtAssignedContainer()
                    && BombardmentQueries.IsCivilianTarget(building)
                )
                .Select(building => new BombardmentTarget
                {
                    Type = BombardmentTargetType.Building,
                    Entity = building,
                    Resistance = building.Bombardment,
                })
                .ToList();
        }

        /// <summary>
        /// Adds damageable planetary resource-capacity targets to a target list.
        /// </summary>
        /// <param name="planet">Planet supplying the resource capacities.</param>
        /// <param name="targets">Target list to update.</param>
        private void AddResourceTargets(Planet planet, List<BombardmentTarget> targets)
        {
            if (planet.EnergyCapacity > 0)
            {
                targets.Add(
                    new BombardmentTarget
                    {
                        Type = BombardmentTargetType.EnergyCapacity,
                        Resistance = _game.Config.Combat.Bombardment.EnergyResistance,
                    }
                );
            }

            if (planet.NumRawResourceNodes > 0)
            {
                targets.Add(
                    new BombardmentTarget
                    {
                        Type = BombardmentTargetType.RawResources,
                        Resistance = _game.Config.Combat.Bombardment.AllocatedEnergyResistance,
                    }
                );
            }
        }

        /// <summary>
        /// Determines whether a strike overcomes a target's resistance.
        /// </summary>
        /// <param name="resistance">Resistance of the selected target.</param>
        /// <returns>True when the strike succeeds.</returns>
        private bool RollStrike(int resistance)
        {
            GameConfig.BombardmentConfig config = _game.Config.Combat.Bombardment;
            int roll = _provider.NextInt(config.StrikeRollMinimum, config.StrikeRollMaximum + 1);
            return resistance < roll;
        }

        /// <summary>
        /// Applies a successful strike and records its outcome.
        /// </summary>
        /// <param name="planet">Planet containing the target.</param>
        /// <param name="target">Target selected for the strike.</param>
        /// <param name="result">Bombardment result receiving the strike details.</param>
        private void ApplyStrike(Planet planet, BombardmentTarget target, BombardmentResult result)
        {
            switch (target.Type)
            {
                case BombardmentTargetType.Regiment:
                    Regiment regiment = (Regiment)target.Entity;
                    result.DestroyedRegiments.Add(regiment);
                    _game.DeleteNode(regiment);
                    break;
                case BombardmentTargetType.Headquarters:
                case BombardmentTargetType.Building:
                    if (target.Type == BombardmentTargetType.Headquarters)
                        result.HeadquartersDestroyed = true;
                    if (target.Entity is not Building building)
                        break;

                    result.DestroyedBuildings.Add(building);
                    if (string.IsNullOrEmpty(building.OwnerInstanceID))
                    {
                        _game.DetachNode(building);
                    }
                    else
                    {
                        _game.DeleteNode(building);
                    }
                    break;
                case BombardmentTargetType.EnergyCapacity:
                    planet.EnergyCapacity--;
                    result.EnergyCapacityDamage++;
                    break;
                case BombardmentTargetType.RawResources:
                    planet.NumRawResourceNodes--;
                    result.RawResourceDamage++;
                    break;
            }

            result.SuccessfulStrikes++;
        }

        /// <summary>
        /// Determines whether the defending headquarters is an eligible target.
        /// </summary>
        /// <param name="planet">Planet containing the headquarters.</param>
        /// <param name="defenderId">Defending faction instance ID.</param>
        /// <param name="headquarters">The defending mobile facility, or null for a fixed headquarters.</param>
        /// <returns>True when the headquarters is present and vulnerable to bombardment.</returns>
        private bool TryGetHeadquartersTarget(
            Planet planet,
            string defenderId,
            out Building headquarters
        )
        {
            headquarters = null;
            if (string.IsNullOrEmpty(defenderId))
                return false;

            Faction defender = _game.GetFactionByOwnerInstanceID(defenderId);
            HeadquartersSettings settings = defender.Settings.Headquarters;
            if (!settings.IsBombardable || defender.HasLostHeadquarters)
                return false;
            if (!settings.IsMobile)
                return planet.IsHeadquarters;

            headquarters = planet
                .GetChildren<Building>()
                .FirstOrDefault(building =>
                    building.InstanceID == defender.HeadquartersUnitInstanceID
                    && building.BuildingType == BuildingType.Headquarters
                    && building.OwnerInstanceID == defenderId
                    && building.IsAtAssignedContainer()
                );
            return headquarters != null;
        }

        /// <summary>
        /// Destroys stationed planetary assets and resolves effects on eligible personnel.
        /// </summary>
        /// <param name="planet">Planet being destroyed.</param>
        /// <param name="planetDestroyer">The ship responsible for the destruction.</param>
        /// <param name="result">Bombardment result receiving personnel consequences.</param>
        private void DestroyPlanet(
            Planet planet,
            CapitalShip planetDestroyer,
            BombardmentResult result
        )
        {
            planet.IsDestroyed = true;
            result.PlanetDestroyed = true;
            HashSet<string> capturedUnitIds = result
                .DefendingUnits.Select(snapshot => snapshot.Unit.GetInstanceID())
                .ToHashSet();

            foreach (
                IManufacturable unit in planet
                    .GetChildren<IManufacturable>(includeDisabled: true)
                    .Where(unit =>
                        unit.IsActive()
                        || unit is Building { BuildingType: BuildingType.Headquarters }
                    )
                    .Where(unit => unit.IsAtAssignedContainer())
                    .ToList()
            )
            {
                if (capturedUnitIds.Add(unit.GetInstanceID()))
                    result.DefendingUnits.Add(new CombatUnitSnapshot(unit));

                if (unit is Building building)
                    result.DestroyedBuildings.Add(building);
                else if (unit is Regiment regiment)
                    result.DestroyedRegiments.Add(regiment);

                result.Events.Add(
                    new GameObjectDestroyedResult
                    {
                        DestroyedObject = unit,
                        DestroyedBy = planetDestroyer,
                        Context = planet,
                        Reason = UnitDestructionReason.Combat,
                        Tick = _game.CurrentTick,
                    }
                );
                if (string.IsNullOrEmpty(unit.GetOwnerInstanceID()))
                    _game.DetachNode(unit);
                else
                    _game.DeleteNode(unit);
            }

            result.HeadquartersDestroyed =
                planet.IsHeadquarters
                || (
                    string.IsNullOrEmpty(result.DefenderOwnerInstanceID)
                    && HeadquartersQueries.GetFixedHeadquartersFaction(_game, planet) != null
                );

            _game.NeutralizeDestroyedPlanet(planet);

            foreach (
                Officer officer in planet
                    .GetAllOfficers()
                    .Where(officer =>
                        !officer.IsMain && !officer.IsKilled && officer.Movement == null
                    )
                    .ToList()
            )
            {
                if (
                    !RollBombardmentPercent(
                        _game.Config.Combat.Bombardment.DestroyPlanetPersonnelInjuryPercent
                    )
                )
                    continue;

                officer.ApplyInjury(1, _game.Config.Recovery.MaxInjuryPoints);
                result.Events.Add(
                    new OfficerInjuredResult
                    {
                        Officer = officer,
                        ParentAtInjury = officer.GetParent(),
                        Severity = 1,
                        Tick = _game.CurrentTick,
                    }
                );

                if (
                    !RollBombardmentPercent(
                        _game.Config.Combat.Bombardment.DestroyPlanetMinorPersonnelDeathPercent
                    )
                )
                    continue;

                ISceneNode parentAtDeath = officer.GetParent();
                _personnelCommands.MarkOfficerKilled(officer);
                result.Events.Add(
                    new OfficerKilledResult
                    {
                        TargetOfficer = officer,
                        ParentAtDeath = parentAtDeath,
                        Context = planet,
                        Tick = _game.CurrentTick,
                    }
                );
            }
        }

        /// <summary>
        /// Rolls a percentage chance for a bombardment event.
        /// </summary>
        /// <param name="chance">Percentage chance threshold.</param>
        /// <returns>True when the roll succeeds.</returns>
        private bool RollBombardmentPercent(int chance)
        {
            return _provider.NextInt(0, 100) < chance;
        }

        private class BombardmentTarget
        {
            public BombardmentTargetType Type;
            public IGameEntity Entity;
            public int Resistance;
        }

        private enum BombardmentTargetType
        {
            Regiment,
            Building,
            Headquarters,
            EnergyCapacity,
            RawResources,
        }
    }
}
