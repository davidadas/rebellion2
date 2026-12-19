using System;
using Rebellion.Game;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Calculates sustained output from the installed banks and their projectile settings.
    /// </summary>
    internal sealed class SpaceCombatDamageCalculator
    {
        private static readonly int[] DamageLaneOrder = { 1, 0, 2 };

        private readonly GameConfig.SpaceCombatConfig _config;
        private readonly ShipComponentCollection _components;
        private readonly SpaceCombatComponentDamage _componentDamage;
        private readonly WeaponLane[][] _arcs;
        private readonly WeaponLane[][] _targetArcs = new WeaponLane[4][];
        private readonly bool _isStarfighter;
        private readonly int _craftPerSquadron;
        private readonly float _recharge;
        private readonly float _maximumHull;
        private readonly float _hullPerCraft;
        private int _weaponAvailability = -1;
        private WeaponLane _torpedoes;
        private bool _hasLasers;
        private bool _hasWeapons;
        private bool _hasFractionalFighterStrength;
        private bool _hasDamageFactors;
        private double _maximumRange;

        /// <summary>
        /// Gets whether the encounter assigned this unit to a laser formation.
        /// </summary>
        internal bool HasLasers => _hasLasers;

        /// <summary>
        /// Gets whether the unit's starting weapon ratings qualify it for an armed formation.
        /// </summary>
        internal bool HasWeapons => _hasWeapons;

        /// <summary>
        /// Gets the primary weapon range used to order the starting formations.
        /// </summary>
        internal double MaximumActiveRange => _maximumRange;

        /// <summary>
        /// Gets the current torpedo strength available for an attack run.
        /// </summary>
        internal int TorpedoStrength
        {
            get
            {
                RefreshWeapons();
                return (int)_torpedoes.Charge;
            }
        }

        /// <summary>
        /// Captures a capital ship's charge ratings for one battle.
        /// </summary>
        /// <param name="ship">The firing ship.</param>
        /// <param name="config">The combat rules.</param>
        /// <param name="componentDamage">The detached health of its installed mounts.</param>
        internal SpaceCombatDamageCalculator(
            CapitalShip ship,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatComponentDamage componentDamage = null
        )
        {
            _config = config;
            _components = ship.Components;
            _componentDamage = componentDamage;
            _maximumHull = Math.Max(ship.MaxHullStrength, 1);
            _arcs = new WeaponLane[CapitalShip.WeaponArcs.Count][];
            for (int arc = 0; arc < _arcs.Length; arc++)
                _arcs[arc] = new WeaponLane[3];
            _recharge = (float)(
                Math.Max(ship.WeaponRecharge, 0)
                * (double)(float)Math.Max(config.AutoResolveCapitalWeaponRechargeMultiplier, 0)
            );
            RefreshWeapons();
        }

        /// <summary>
        /// Captures a squadron's equipment and its per-craft combat ratings.
        /// </summary>
        /// <param name="fighter">The firing squadron.</param>
        /// <param name="config">The combat rules.</param>
        /// <param name="componentDamage">Detached health of the squadron's mounts during combat.</param>
        internal SpaceCombatDamageCalculator(
            Starfighter fighter,
            GameConfig.SpaceCombatConfig config,
            SpaceCombatComponentDamage componentDamage = null
        )
        {
            _config = config;
            _components = fighter.Components;
            _componentDamage = componentDamage;
            _isStarfighter = true;
            _craftPerSquadron = Math.Max(fighter.MaxSquadronSize, 0);
            _hullPerCraft = (float)Math.Max(config.AutoResolveFighterHullPerCraft, 1);
            _maximumHull = (float)(_craftPerSquadron * (double)_hullPerCraft);
            _arcs = new[] { new WeaponLane[3] };
            _recharge = (float)Math.Max(config.AutoResolveFighterWeaponRechargeMultiplier, 0);
            RefreshWeapons();
        }

        /// <summary>
        /// Calculates the rate applied to a target's current layer.
        /// </summary>
        /// <param name="hullFraction">The surviving fraction of the combatant.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <param name="maneuverRatio">The firing unit's maneuverability relative to the target.</param>
        /// <param name="targetHasShields">Whether the target still has shields.</param>
        /// <param name="weaponDamage">The original recharge penalty from weapon system damage.</param>
        /// <returns>The damage applied per combat step.</returns>
        internal double GetDamageRate(
            double hullFraction,
            bool targetsFighters,
            double maneuverRatio,
            bool targetHasShields,
            int weaponDamage = 0
        ) =>
            GetDamageRates(
                    hullFraction,
                    targetsFighters,
                    maneuverRatio,
                    targetHasShields,
                    weaponDamage
                )
                .Against(targetHasShields);

        /// <summary>
        /// Calculates delivered output separately for shields, hull, and installed parts.
        /// </summary>
        /// <param name="hullFraction">The surviving fraction of the combatant.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <param name="maneuverRatio">The firing unit's maneuverability relative to the target.</param>
        /// <param name="targetHasShields">Whether the target has shields at the start of this firing step.</param>
        /// <param name="weaponDamage">The original recharge penalty from weapon system damage.</param>
        /// <returns>The damage rates for the selected firing arc.</returns>
        internal SpaceCombatDamageRates GetDamageRates(
            double hullFraction,
            bool targetsFighters,
            double maneuverRatio,
            bool targetHasShields,
            int weaponDamage = 0
        )
        {
            float recharge = (float)GetRechargeRate(hullFraction, weaponDamage);
            if (recharge <= 0 || hullFraction <= 0 || _maximumHull <= 0)
                return default;

            RefreshWeapons();
            WeaponLane[] arc = _targetArcs[TargetIndex(targetsFighters, targetHasShields)];
            if (arc == null)
                return default;

            double hull = (float)(_maximumHull * hullFraction);
            double bankSize = arc[0].Charge + arc[1].Charge + arc[2].Charge;
            if (_isStarfighter)
            {
                bankSize = ScaleForHull((float)(bankSize * _craftPerSquadron), hull);
                // Stock squadrons use whole weapon counts when calculating charge.
                if (!_hasFractionalFighterStrength)
                    bankSize = Math.Truncate(bankSize);
            }

            float normalizedCount = (float)(bankSize / recharge);
            if (normalizedCount <= 0)
                return default;

            float turnRatio = Math.Max(
                (float)maneuverRatio,
                (float)Math.Max(_config.AutoResolveMinimumManeuverRatio, 0)
            );
            float damage = 0;
            double shield = 0;
            double hullDamage = 0;
            double shieldSubsystem = 0;
            double hullSubsystem = 0;
            foreach (int lane in DamageLaneOrder)
            {
                WeaponLane weapons = arc[lane];
                if (weapons.Strength <= 0)
                    continue;

                double strength = _isStarfighter
                    ? weapons.Strength * _craftPerSquadron
                    : weapons.Strength;
                float laneDamage = GetLaneDamage(strength, lane, targetsFighters);
                if (targetsFighters && lane != 1)
                    laneDamage = (float)((double)laneDamage * turnRatio);
                double contribution = _isStarfighter ? ScaleForHull(laneDamage, hull) : laneDamage;
                AddContribution(weapons, contribution);
            }

            if (_isStarfighter && !targetsFighters && !targetHasShields && _torpedoes.Strength > 0)
            {
                float torpedoDamage = (float)(
                    _torpedoes.Strength
                    * _craftPerSquadron
                    * (float)Math.Max(_config.AutoResolveTorpedoDamagePerStrength, 0)
                );
                torpedoDamage = (float)ScaleForHull(torpedoDamage, hull);
                AddContribution(_torpedoes, ScaleForHull(torpedoDamage, hull));
            }

            if (!_hasDamageFactors)
                return new SpaceCombatDamageRates(damage / (double)normalizedCount);

            return new SpaceCombatDamageRates(
                shield / normalizedCount,
                hullDamage / normalizedCount,
                shieldSubsystem / normalizedCount,
                hullSubsystem / normalizedCount,
                damage > 0
            );

            void AddContribution(WeaponLane weapons, double contribution)
            {
                damage = (float)(damage + contribution);
                if (!_hasDamageFactors)
                    return;

                double unit = contribution / weapons.Strength;
                shield += unit * weapons.Shield;
                hullDamage += unit * weapons.Hull;
                shieldSubsystem += unit * weapons.ShieldSubsystem;
                hullSubsystem += unit * weapons.HullSubsystem;
            }
        }

        /// <summary>
        /// Calculates the available weapon recharge after hull and system damage.
        /// </summary>
        /// <param name="hullFraction">The surviving fraction of the full combatant.</param>
        /// <param name="weaponDamage">The original recharge penalty from weapon system damage.</param>
        /// <returns>The recharge available per combat step.</returns>
        internal double GetRechargeRate(double hullFraction, int weaponDamage = 0)
        {
            if (hullFraction <= 0 || _maximumHull <= 0)
                return 0;

            double hull = (float)(_maximumHull * hullFraction);
            if (_isStarfighter)
                return hull * _recharge / _hullPerCraft;

            float scaledRecharge = (float)ScaleForHull(_recharge, hull);
            return Math.Max(
                scaledRecharge - (double)_recharge * 0.25 * Math.Clamp(weaponDamage, 0, 4),
                0
            );
        }

        /// <summary>
        /// Recalculates firing arcs when a capital mount's simulated availability changes.
        /// </summary>
        private void RefreshWeapons()
        {
            int availability = _componentDamage?.WeaponAvailability ?? 0;
            if (availability == _weaponAvailability)
                return;

            bool captureFormation = _weaponAvailability < 0;
            _weaponAvailability = availability;
            _hasDamageFactors = false;
            _torpedoes = default;
            foreach (WeaponLane[] arc in _arcs)
                Array.Clear(arc, 0, arc.Length);

            foreach (var (mount, bank) in _components.EnumerateWeaponBanks(operationalOnly: false))
            {
                int lane = bank.WeaponType switch
                {
                    HardpointWeaponType.LaserCannon => 0,
                    HardpointWeaponType.IonCannon => 1,
                    HardpointWeaponType.Turbolaser when !_isStarfighter => 2,
                    HardpointWeaponType.TorpedoLauncher when _isStarfighter => 3,
                    _ => -1,
                };
                if (lane < 0 || bank.VolleyDamage <= 0)
                    continue;

                bool operational =
                    _componentDamage?.IsOperational(mount)
                    ?? (mount.GetCampaignHealth(_isStarfighter) ?? mount.Health) > 0;
                if (_isStarfighter && !operational)
                    continue;

                int arc = _isStarfighter ? 0 : (int)mount.BatteryArc;
                ref WeaponLane weapons = ref (lane == 3 ? ref _torpedoes : ref _arcs[arc][lane]);
                weapons.Charge += bank.VolleyDamage;
                // Equipment damage reduces output without changing the formation's assigned role.
                if (captureFormation && lane != 3)
                {
                    _hasLasers |= lane == 0;
                    _hasWeapons = true;
                    _maximumRange = Math.Max(_maximumRange, bank.Range);
                }
                if (operational)
                    _hasDamageFactors |= weapons.Add(bank);
            }

            _hasFractionalFighterStrength =
                _isStarfighter && (_arcs[0][0].Strength % 1 != 0 || _arcs[0][1].Strength % 1 != 0);
            for (int target = 0; target < _targetArcs.Length; target++)
                _targetArcs[target] = SelectStrongestArc(
                    targetsFighters: (target & 2) != 0,
                    targetHasShields: (target & 1) != 0
                );
        }

        /// <summary>
        /// Selects the first arc with the greatest weighted output for the target.
        /// </summary>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <param name="targetHasShields">Whether to score shield or hull output.</param>
        /// <returns>The selected arc, or null if the banks cannot damage this target.</returns>
        /// <param name="applyFactors">Whether to score the projectile's layer multipliers.</param>
        private WeaponLane[] SelectStrongestArc(
            bool targetsFighters,
            bool targetHasShields,
            bool applyFactors = true
        )
        {
            WeaponLane[] selected = null;
            float maximum = 0;
            for (int index = 0; index < _arcs.Length; index++)
            {
                WeaponLane[] arc = _arcs[(int)CapitalShip.WeaponArcs[index]];
                double weighted = (double)Score(arc[2], 2) + Score(arc[1], 1) + Score(arc[0], 0);
                if (weighted > maximum)
                {
                    selected = arc;
                    maximum = (float)weighted;
                }
            }

            if (selected == null && _hasDamageFactors && applyFactors)
                return SelectStrongestArc(targetsFighters, targetHasShields, applyFactors: false);
            return selected;

            float Score(WeaponLane weapons, int lane)
            {
                double strength =
                    !applyFactors ? weapons.Strength
                    : targetHasShields ? weapons.Shield
                    : weapons.Hull;
                if (_isStarfighter)
                    strength *= _craftPerSquadron;
                return GetLaneDamage(strength, lane, targetsFighters);
            }
        }

        /// <summary>
        /// Locates the selected arc for the target's class and shield state.
        /// </summary>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <param name="targetHasShields">Whether the target still has shields.</param>
        /// <returns>The index of the selected arc.</returns>
        private static int TargetIndex(bool targetsFighters, bool targetHasShields) =>
            (targetsFighters ? 2 : 0) + (targetHasShields ? 1 : 0);

        /// <summary>
        /// Converts one weapon category's rating to damage before hull and maneuver scaling.
        /// </summary>
        /// <param name="strength">The weapon rating in this arc.</param>
        /// <param name="lane">The laser, ion, or turbolaser category.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <returns>The rounded damage amount.</returns>
        private float GetLaneDamage(double strength, int lane, bool targetsFighters)
        {
            if (targetsFighters && lane == 1)
                return 0;

            float factor = 1;
            if (lane == 0 && !targetsFighters)
                factor = (float)Math.Max(_config.LaserCannonCapitalDamageMultiplier, 0);
            else if (lane == 2 && targetsFighters)
                factor = (float)Math.Max(_config.TurbolaserFighterDamageMultiplier, 0);

            float damageScale = (float)Math.Max(_config.AutoResolveWeaponDamagePerStrength, 0);
            return (float)((double)damageScale * factor * strength);
        }

        /// <summary>
        /// Scales a rating by the remaining fraction of the full vessel.
        /// </summary>
        /// <param name="value">The rating at full hull.</param>
        /// <param name="hull">The remaining hull strength.</param>
        /// <returns>The scaled rating.</returns>
        private double ScaleForHull(float value, double hull) => hull * value / _maximumHull;

        /// <summary>
        /// Accumulates one weapon type on an arc. The installed capacity sets the charge
        /// divisor while only the operational banks deliver damage.
        /// </summary>
        private struct WeaponLane
        {
            internal double Charge;
            internal double Strength;
            internal double Shield;
            internal double Hull;
            internal double ShieldSubsystem;
            internal double HullSubsystem;

            /// <summary>
            /// Weights one operational bank by its projectile settings.
            /// </summary>
            /// <param name="bank">The installed bank.</param>
            /// <returns>Whether the projectile changes the ordinary damage factors.</returns>
            internal bool Add(WeaponBank bank)
            {
                double damage = bank.VolleyDamage;
                ProjectileDamageFactors factors = bank.Projectile?.DamageFactors;
                double shield = damage * GetFactor(factors?.Shield ?? 1);
                double hull = damage * GetFactor(factors?.Hull ?? 1);
                double subsystem = GetFactor(factors?.Subsystem ?? 1);
                Strength += damage;
                Shield += shield;
                Hull += hull;
                ShieldSubsystem += shield * subsystem;
                HullSubsystem += hull * subsystem;
                return shield != damage || hull != damage || subsystem != 1;
            }

            /// <summary>
            /// Gets a usable multiplier from the authored value.
            /// </summary>
            /// <param name="factor">The authored multiplier.</param>
            /// <returns>The multiplier used by the resolver.</returns>
            private static double GetFactor(double factor) =>
                double.IsFinite(factor) ? Math.Max(factor, 0) : 1;
        }
    }

    /// <summary>
    /// The attack's output against each defensive layer and its components.
    /// </summary>
    internal readonly struct SpaceCombatDamageRates
    {
        internal readonly double Shield;
        internal readonly double Hull;
        internal readonly double ShieldSubsystem;
        internal readonly double HullSubsystem;
        internal readonly bool HasPositiveOutput;

        /// <summary>
        /// Creates a hit with equal output against each layer.
        /// </summary>
        /// <param name="damage">The unmodified damage rate.</param>
        internal SpaceCombatDamageRates(double damage)
            : this(damage, damage, damage, damage, damage > 0) { }

        /// <summary>
        /// Creates the rates of a hit with projectile multipliers.
        /// </summary>
        /// <param name="shield">The shield damage.</param>
        /// <param name="hull">The hull damage.</param>
        /// <param name="shieldSubsystem">The adjusted subsystem output during shield absorption.</param>
        /// <param name="hullSubsystem">The adjusted subsystem output after the shields.</param>
        /// <param name="hasPositiveOutput">Whether weapons produced damage before layer multipliers.</param>
        internal SpaceCombatDamageRates(
            double shield,
            double hull,
            double shieldSubsystem,
            double hullSubsystem,
            bool hasPositiveOutput
        )
        {
            Shield = shield;
            Hull = hull;
            ShieldSubsystem = shieldSubsystem;
            HullSubsystem = hullSubsystem;
            HasPositiveOutput = hasPositiveOutput;
        }

        /// <summary>
        /// Chooses the rate against a unit's current defensive layer.
        /// </summary>
        /// <param name="hasShields">Whether the target has shields.</param>
        /// <returns>The damage rate against the current layer.</returns>
        internal double Against(bool hasShields) => hasShields ? Shield : Hull;
    }
}
