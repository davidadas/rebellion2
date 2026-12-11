using System;
using Rebellion.Game;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Owns a combatant's weapon-bank snapshot and calculates sustained damage rates.
    /// </summary>
    internal sealed class SpaceCombatDamageCalculator
    {
        private static readonly int[] DamageLaneOrder = { 1, 0, 2 };

        private readonly GameConfig.SpaceCombatConfig _config;
        private readonly double[] _capitalTargetBank;
        private readonly double[] _fighterTargetBank;
        private readonly double[] _capitalTargetSubsystemAdjustments;
        private readonly double[] _fighterTargetSubsystemAdjustments;
        private readonly bool _isStarfighter;
        private readonly bool _hasFractionalFighterStrength;
        private readonly float _recharge;
        private readonly double _torpedoes;
        private readonly double _torpedoSubsystemAdjustment;
        private readonly float _maximumHull;
        private readonly float _hullPerCraft;

        /// <summary>
        /// Gets whether the captured banks contain laser cannons.
        /// </summary>
        internal bool HasLasers { get; }

        /// <summary>
        /// Gets whether the captured banks contain any primary weapons.
        /// </summary>
        internal bool HasWeapons { get; }

        /// <summary>
        /// Gets the greatest range among primary weapon categories with active banks.
        /// </summary>
        internal double MaximumActiveRange { get; }

        /// <summary>
        /// Captures a capital ship's firing arcs and recharge rating for one battle.
        /// </summary>
        /// <param name="ship">The firing ship.</param>
        /// <param name="config">The combat rules.</param>
        internal SpaceCombatDamageCalculator(CapitalShip ship, GameConfig.SpaceCombatConfig config)
        {
            _config = config;
            _maximumHull = Math.Max(ship.MaxHullStrength, 1);
            var banks = new double[CapitalShip.WeaponArcs.Count][];
            double[][] subsystemAdjustments = null;
            for (int arc = 0; arc < banks.Length; arc++)
                banks[arc] = new double[3];

            Span<double> ranges = stackalloc double[3];
            ranges.Clear();
            // Use the authored ratings. GetRechargeRate applies the carried weapon damage.
            foreach (
                var (mount, bank) in ship.Components.EnumerateWeaponBanks(operationalOnly: false)
            )
            {
                int lane = bank.WeaponType switch
                {
                    HardpointWeaponType.LaserCannon => 0,
                    HardpointWeaponType.IonCannon => 1,
                    HardpointWeaponType.Turbolaser => 2,
                    _ => -1,
                };
                if (lane < 0)
                    continue;

                double damage = bank.VolleyDamage;
                int arc = (int)mount.BatteryArc;
                banks[arc][lane] += damage;
                if (damage > 0)
                    ranges[lane] = Math.Max(ranges[lane], bank.Range);
                double subsystemDelta = GetSubsystemStrengthDelta(bank, damage);
                if (subsystemDelta != 0)
                {
                    subsystemAdjustments ??= new double[banks.Length][];
                    (subsystemAdjustments[arc] ??= new double[3])[lane] += subsystemDelta;
                }
            }
            for (int index = 0; index < banks.Length; index++)
            {
                double[] arc = banks[index];
                double[] adjustments = subsystemAdjustments?[index];
                HasLasers |= arc[0] > 0;
                for (int lane = 0; lane < arc.Length; lane++)
                {
                    arc[lane] = Math.Max(arc[lane], 0);
                    if (arc[lane] <= 0)
                        continue;
                    HasWeapons = true;
                    MaximumActiveRange = Math.Max(MaximumActiveRange, ranges[lane]);
                    if (adjustments != null)
                        adjustments[lane] /= arc[lane];
                }
            }
            int capitalArc = SelectStrongestArc(banks, targetsFighters: false);
            if (capitalArc >= 0)
            {
                _capitalTargetBank = banks[capitalArc];
                _capitalTargetSubsystemAdjustments = subsystemAdjustments?[capitalArc];
            }
            int fighterArc = SelectStrongestArc(banks, targetsFighters: true);
            if (fighterArc >= 0)
            {
                _fighterTargetBank = banks[fighterArc];
                _fighterTargetSubsystemAdjustments = subsystemAdjustments?[fighterArc];
            }
            _recharge = (float)(
                Math.Max(ship.WeaponRecharge, 0)
                * (double)(float)Math.Max(config.AutoResolveCapitalWeaponRechargeMultiplier, 0)
            );
        }

        /// <summary>
        /// Captures a squadron's full weapon bank and torpedo capacity for one battle.
        /// </summary>
        /// <param name="fighter">The firing squadron.</param>
        /// <param name="config">The combat rules.</param>
        internal SpaceCombatDamageCalculator(
            Starfighter fighter,
            GameConfig.SpaceCombatConfig config
        )
        {
            _config = config;
            _isStarfighter = true;
            int maximumCraft = Math.Max(fighter.MaxSquadronSize, 0);
            _hullPerCraft = (float)Math.Max(config.AutoResolveFighterHullPerCraft, 1);
            _maximumHull = (float)(maximumCraft * (double)_hullPerCraft);
            double laser = 0;
            double ion = 0;
            double torpedo = 0;
            double laserSubsystemDelta = 0;
            double ionSubsystemDelta = 0;
            double torpedoSubsystemDelta = 0;
            double laserRange = 0;
            double ionRange = 0;
            foreach (var (_, bank) in fighter.Components.EnumerateWeaponBanks())
            {
                double damage = bank.VolleyDamage;
                switch (bank.WeaponType)
                {
                    case HardpointWeaponType.LaserCannon:
                        laser += damage;
                        laserSubsystemDelta += GetSubsystemStrengthDelta(bank, damage);
                        if (damage > 0)
                            laserRange = Math.Max(laserRange, bank.Range);
                        break;
                    case HardpointWeaponType.IonCannon:
                        ion += damage;
                        ionSubsystemDelta += GetSubsystemStrengthDelta(bank, damage);
                        if (damage > 0)
                            ionRange = Math.Max(ionRange, bank.Range);
                        break;
                    case HardpointWeaponType.TorpedoLauncher:
                        torpedo += damage;
                        torpedoSubsystemDelta += GetSubsystemStrengthDelta(bank, damage);
                        break;
                }
            }
            _hasFractionalFighterStrength = laser % 1 != 0 || ion % 1 != 0;
            var banks = new[]
            {
                new double[]
                {
                    Math.Max(laser, 0) * maximumCraft,
                    Math.Max(ion, 0) * maximumCraft,
                    0,
                },
            };
            HasLasers = banks[0][0] > 0;
            HasWeapons = banks[0][0] + banks[0][1] > 0;
            MaximumActiveRange = Math.Max(
                HasLasers ? laserRange : 0,
                banks[0][1] > 0 ? ionRange : 0
            );
            if (SelectStrongestArc(banks, targetsFighters: false) >= 0)
                _capitalTargetBank = banks[0];
            if (SelectStrongestArc(banks, targetsFighters: true) >= 0)
                _fighterTargetBank = banks[0];
            if (laserSubsystemDelta != 0 || ionSubsystemDelta != 0)
            {
                var adjustments = new[]
                {
                    laser > 0 ? laserSubsystemDelta / laser : 0,
                    ion > 0 ? ionSubsystemDelta / ion : 0,
                    0,
                };
                _capitalTargetSubsystemAdjustments = adjustments;
                _fighterTargetSubsystemAdjustments = adjustments;
            }
            _torpedoes = Math.Max(torpedo, 0) * maximumCraft;
            _torpedoSubsystemAdjustment = torpedo > 0 ? torpedoSubsystemDelta / torpedo : 0;
            _recharge = (float)Math.Max(config.AutoResolveFighterWeaponRechargeMultiplier, 0);
        }

        /// <summary>
        /// Calculates the strongest usable arc's output over its recharge time.
        /// </summary>
        /// <param name="hullFraction">The surviving fraction of the full combatant.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <param name="maneuverRatio">The firing unit's maneuverability divided by the target's.</param>
        /// <param name="targetHasShields">Whether the target still has shields.</param>
        /// <param name="weaponDamage">The number of damaged capital-ship weapon systems.</param>
        /// <returns>The damage applied per combat step.</returns>
        internal double GetDamageRate(
            double hullFraction,
            bool targetsFighters,
            double maneuverRatio,
            bool targetHasShields,
            int weaponDamage = 0
        ) =>
            GetDamageRate(
                hullFraction,
                targetsFighters,
                maneuverRatio,
                targetHasShields,
                out _,
                includeSubsystemDamage: false,
                weaponDamage
            );

        /// <summary>
        /// Calculates the attack output and the part affected by subsystem multipliers.
        /// </summary>
        /// <param name="hullFraction">The surviving fraction of the full combatant.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <param name="maneuverRatio">The firing unit's maneuverability divided by the target's.</param>
        /// <param name="targetHasShields">Whether the target still has shields.</param>
        /// <param name="subsystemDamage">The attack output after projectile subsystem multipliers.</param>
        /// <param name="includeSubsystemDamage">Whether to calculate subsystem output.</param>
        /// <param name="weaponDamage">The number of damaged capital-ship weapon systems.</param>
        /// <returns>The ordinary damage applied per combat step.</returns>
        internal double GetDamageRate(
            double hullFraction,
            bool targetsFighters,
            double maneuverRatio,
            bool targetHasShields,
            out double subsystemDamage,
            bool includeSubsystemDamage,
            int weaponDamage = 0
        )
        {
            subsystemDamage = 0;
            float recharge = (float)GetRechargeRate(hullFraction, weaponDamage);
            if (recharge <= 0 || hullFraction <= 0 || _maximumHull <= 0)
                return 0;

            double[] bank = targetsFighters ? _fighterTargetBank : _capitalTargetBank;
            if (bank == null)
                return 0;

            double hull = (float)(_maximumHull * hullFraction);
            double bankSize = bank[0] + bank[1] + bank[2];
            if (_isStarfighter)
            {
                bankSize = ScaleForHull((float)bankSize, hull);
                // The original resolver scales whole weapon counts in stock squadrons.
                if (!_hasFractionalFighterStrength)
                    bankSize = Math.Truncate(bankSize);
            }

            float normalizedCount = (float)(bankSize / recharge);
            if (normalizedCount <= 0)
                return 0;

            float turnRatio = Math.Max(
                (float)maneuverRatio,
                (float)Math.Max(_config.AutoResolveMinimumManeuverRatio, 0)
            );
            float damage = 0;
            double subsystemDelta = 0;
            double[] adjustments = null;
            if (includeSubsystemDamage)
                adjustments = targetsFighters
                    ? _fighterTargetSubsystemAdjustments
                    : _capitalTargetSubsystemAdjustments;
            foreach (int lane in DamageLaneOrder)
            {
                if (bank[lane] <= 0)
                    continue;

                float laneDamage = GetLaneDamage(bank, lane, targetsFighters);
                if (targetsFighters && lane != 1)
                    laneDamage = (float)((double)laneDamage * turnRatio);
                double contribution = _isStarfighter ? ScaleForHull(laneDamage, hull) : laneDamage;
                damage = (float)(damage + contribution);
                if (adjustments != null)
                    subsystemDelta += contribution * adjustments[lane];
            }

            if (_isStarfighter && !targetsFighters && !targetHasShields && _torpedoes > 0)
            {
                float torpedoDamage = (float)(
                    _torpedoes * (float)Math.Max(_config.AutoResolveTorpedoDamagePerStrength, 0)
                );
                torpedoDamage = (float)ScaleForHull(torpedoDamage, hull);
                double contribution = ScaleForHull(torpedoDamage, hull);
                damage = (float)(damage + contribution);
                if (includeSubsystemDamage)
                    subsystemDelta += contribution * _torpedoSubsystemAdjustment;
            }

            if (includeSubsystemDamage)
                subsystemDamage = Math.Max(damage + subsystemDelta, 0) / normalizedCount;
            return damage / (double)normalizedCount;
        }

        /// <summary>
        /// Calculates the available weapon recharge after hull and system damage.
        /// </summary>
        /// <param name="hullFraction">The surviving fraction of the full combatant.</param>
        /// <param name="weaponDamage">The number of damaged capital-ship weapon systems.</param>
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
        /// Selects the first arc with the greatest weighted output for the target category.
        /// </summary>
        /// <param name="banks">The captured bank strength for each arc.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <returns>The selected arc index, or -1 when no bank can damage this target category.</returns>
        private int SelectStrongestArc(double[][] banks, bool targetsFighters)
        {
            int selected = -1;
            float maximum = 0;
            for (int index = 0; index < banks.Length; index++)
            {
                int arc = (int)CapitalShip.WeaponArcs[index];
                double[] bank = banks[arc];
                double damage =
                    (double)GetLaneDamage(bank, 2, targetsFighters)
                    + GetLaneDamage(bank, 1, targetsFighters)
                    + GetLaneDamage(bank, 0, targetsFighters);
                if (damage > maximum)
                {
                    maximum = (float)damage;
                    selected = arc;
                }
            }
            return selected;
        }

        /// <summary>
        /// Returns a bank's contribution above or below normal subsystem damage.
        /// </summary>
        /// <param name="bank">The firing bank.</param>
        /// <param name="damage">The bank's unmodified volley strength.</param>
        /// <returns>The signed adjustment to subsystem strength.</returns>
        private static double GetSubsystemStrengthDelta(WeaponBank bank, double damage)
        {
            double factor = bank.Projectile?.DamageFactors?.Subsystem ?? 1;
            return damage > 0 && double.IsFinite(factor) ? damage * (Math.Max(factor, 0) - 1) : 0;
        }

        /// <summary>
        /// Calculates one weapon category's weighted output before maneuver and hull scaling.
        /// </summary>
        /// <param name="bank">The selected firing arc's weapon counts.</param>
        /// <param name="lane">The laser, ion, or turbolaser category index.</param>
        /// <param name="targetsFighters">Whether the target is a squadron.</param>
        /// <returns>The category's rounded damage output.</returns>
        private float GetLaneDamage(double[] bank, int lane, bool targetsFighters)
        {
            if (targetsFighters && lane == 1)
                return 0;

            float factor = 1;
            if (lane == 0 && !targetsFighters)
                factor = (float)Math.Max(_config.LaserCannonCapitalDamageMultiplier, 0);
            else if (lane == 2 && targetsFighters)
                factor = (float)Math.Max(_config.TurbolaserFighterDamageMultiplier, 0);

            float damageScale = (float)Math.Max(_config.AutoResolveWeaponDamagePerStrength, 0);
            return (float)((double)damageScale * factor * bank[lane]);
        }

        /// <summary>
        /// Scales a rounded rating by the surviving hull while retaining the intermediate product.
        /// </summary>
        /// <param name="value">The rating to scale.</param>
        /// <param name="hull">The remaining hull strength.</param>
        /// <returns>The surviving portion of the rating.</returns>
        private double ScaleForHull(float value, double hull)
        {
            return hull * value / _maximumHull;
        }
    }
}
