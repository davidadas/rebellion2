using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.AI
{
    /// <summary>
    /// Holds the force a fleet can bring to another planet after leaving damaged ships behind.
    /// </summary>
    internal sealed class AIFleetDeparture
    {
        private readonly Fleet _fleet;
        private readonly IReadOnlyList<CapitalShip> _ships;
        private readonly IReadOnlyList<CapitalShip> _stranded;
        private readonly IReadOnlyList<(IMovable Unit, CapitalShip Receiver)> _transfers;
        private readonly GameConfig.CombatConfig _config;
        private readonly AIAssessment _assessment;
        private List<PlanetaryAssaultResolver.AssaultTroop> _assaultTroops;
        private List<(int Hull, int MaximumHull, int Shields, int Bombardment)> _bombardmentShips;
        private readonly Dictionary<(long Shield, long Hull), int> _bombardmentAfterDefense = new();
        private readonly Dictionary<Planet, int> _assaultChances = new();
        private int _fighterBombardment;
        private int _bombardmentMultiplier;
        private int _generalBonus;
        private int _regimentCapacity;
        private int _regimentCount;
        private int _regimentStrength;
        private int _totalCombatValue;
        private int _remainingCombatValue;

        internal int CombatStrength { get; }

        /// <summary>
        /// Reads the general combat value of the departing ships and their squadrons.
        /// </summary>
        /// <returns>The combined damage-adjusted combat value.</returns>
        internal int GetCombatValue()
        {
            AssessPassengers();
            return _totalCombatValue;
        }

        /// <summary>
        /// Reads the combat value of stranded ships and any squadrons that stay aboard.
        /// </summary>
        /// <returns>The local strength left after detachment and passenger transfers.</returns>
        internal int GetRemainingCombatValue()
        {
            AssessPassengers();
            return _remainingCombatValue;
        }

        /// <summary>
        /// Captures the departing ships and placements from the movement command's passenger rules.
        /// </summary>
        /// <param name="fleet">The live fleet preparing to leave.</param>
        /// <param name="ships">The capital ships that can travel.</param>
        /// <param name="stranded">The capital ships that stay at the origin.</param>
        /// <param name="transfers">Passage assignments for displaced passengers.</param>
        /// <param name="config">The combat rules for the evaluation.</param>
        /// <param name="assessment">The turn's shared target assessment.</param>
        internal AIFleetDeparture(
            Fleet fleet,
            IReadOnlyList<CapitalShip> ships,
            IReadOnlyList<CapitalShip> stranded,
            IReadOnlyList<(IMovable Unit, CapitalShip Receiver)> transfers,
            GameConfig.CombatConfig config,
            AIAssessment assessment
        )
        {
            _fleet = fleet;
            _ships = ships;
            _stranded = stranded;
            _transfers = transfers;
            _config = config;
            _assessment = assessment;
            CombatStrength = SpaceCombatStrengthCalculator.GetDepartingFleetCombatValue(
                ships,
                transfers,
                fleet.GetOwnerInstanceID(),
                config.SpaceCombat
            );
        }

        /// <summary>
        /// Reads the ready regiment count, capacity, and command-adjusted strength.
        /// </summary>
        /// <returns>The departing ground capabilities.</returns>
        internal (int Count, int Capacity, int Strength) GetRegiments()
        {
            AssessPassengers();
            return (_regimentCount, _regimentCapacity, _regimentStrength);
        }

        /// <summary>
        /// Reads bombardment from the departing ships and carried squadrons.
        /// </summary>
        /// <returns>The attack strength before planetary defense fire.</returns>
        internal int GetBombardmentStrength()
        {
            AssessPassengers();
            return GetBombardmentStrengthAfterVolley(0, 0);
        }

        /// <summary>
        /// Projects bombardment after one concentrated planetary defense volley.
        /// </summary>
        /// <param name="planet">The known target planet.</param>
        /// <returns>The departing force's surviving bombardment strength.</returns>
        internal int GetBombardmentStrengthAfterDefense(Planet planet)
        {
            AssessPassengers();
            var (shield, hull) = _assessment.GetDepartureDefenseFire(planet);
            return GetBombardmentStrengthAfterVolley(shield, hull);
        }

        /// <summary>
        /// Evaluates the departing regiments using the same assault estimate as an intact fleet.
        /// </summary>
        /// <param name="planet">The known target planet.</param>
        /// <returns>The chance of capturing it with at least one surviving regiment.</returns>
        internal int GetAssaultSuccessPercent(Planet planet)
        {
            AssessPassengers();
            if (_assaultTroops.Count == 0)
                return 0;
            if (!_assaultChances.TryGetValue(planet, out int chance))
            {
                chance = PlanetaryAssaultResolver.EstimateSuccessPercent(
                    _assaultTroops,
                    _assessment.GetDepartureAssaultDefense(planet),
                    _config.PlanetaryAssault,
                    minimumRemainingRegiments: 1,
                    attackerLeadershipBonus: _generalBonus
                );
                _assaultChances.Add(planet, chance);
            }
            return chance;
        }

        /// <summary>
        /// Reads the remaining bombardment against a defensive volley using the cached ship ratings.
        /// </summary>
        /// <param name="shieldDamage">The shield damage in the volley.</param>
        /// <param name="hullDamage">The hull damage in the volley.</param>
        /// <returns>The available bombardment or zero when a ship could be lost.</returns>
        private int GetBombardmentStrengthAfterVolley(long shieldDamage, long hullDamage)
        {
            var volley = (shieldDamage, hullDamage);
            if (_bombardmentAfterDefense.TryGetValue(volley, out int strength))
                return strength;
            long total = _fighterBombardment;
            foreach (var ship in _bombardmentShips)
            {
                long remaining = BombardmentQueries.GetHullAfterDefenseFire(
                    ship.Hull,
                    ship.Shields,
                    shieldDamage,
                    hullDamage
                );
                if (remaining <= 0)
                {
                    total = 0;
                    break;
                }
                total += BombardmentQueries.ScaleByCondition(
                    ship.Bombardment,
                    (int)remaining,
                    ship.MaximumHull
                );
            }
            strength = (int)Math.Clamp(total * _bombardmentMultiplier, 0, int.MaxValue);
            _bombardmentAfterDefense.Add(volley, strength);
            return strength;
        }

        /// <summary>
        /// Indexes existing and transferable passengers in ship order for bombardment and assault.
        /// </summary>
        private void AssessPassengers()
        {
            if (_assaultTroops != null)
                return;

            _assaultTroops = new();
            _bombardmentShips = new();
            List<Officer> officers = new();
            var existing = _fleet
                .GetChildren<ISceneNode>(recursive: true)
                .ToLookup(unit => unit.GetParent());
            var transfers = _transfers.ToLookup(
                placement => placement.Receiver,
                placement => placement.Unit
            );

            foreach (CapitalShip ship in _ships)
            {
                _totalCombatValue += ship.GetCombatValue();
                _regimentCapacity += ship.GetRegimentCapacity();
                bool active = BombardmentQueries.IsActiveBombardmentUnit(ship);
                if (active)
                    _bombardmentShips.Add(
                        (
                            ship.CurrentHullStrength,
                            ship.MaxHullStrength,
                            BombardmentQueries.GetEffectiveShieldStrength(ship),
                            ship.Bombardment
                        )
                    );
                foreach (ISceneNode passenger in existing[ship].Concat(transfers[ship]))
                {
                    switch (passenger)
                    {
                        case Officer officer:
                            officers.Add(officer);
                            break;
                        case Regiment
                        {
                            ManufacturingStatus: ManufacturingStatus.Complete,
                            Movement: null
                        } regiment:
                            _regimentCount++;
                            _regimentStrength += regiment.AttackRating;
                            if (active)
                                _assaultTroops.Add(new() { Regiment = regiment, Ship = ship });
                            break;
                        case Starfighter fighter:
                            _totalCombatValue += fighter.GetCombatValue();
                            if (active && BombardmentQueries.IsActiveBombardmentUnit(fighter))
                                _fighterBombardment += BombardmentQueries.ScaleByCondition(
                                    fighter.Bombardment,
                                    fighter.CurrentSquadronSize,
                                    fighter.MaxSquadronSize
                                );
                            break;
                    }
                }
            }

            HashSet<Starfighter> relocatedFighters = _transfers
                .Select(placement => placement.Unit)
                .OfType<Starfighter>()
                .ToHashSet();
            foreach (CapitalShip ship in _stranded)
            {
                _remainingCombatValue += ship.GetCombatValue();
                foreach (ISceneNode passenger in existing[ship])
                    if (passenger is Starfighter fighter && !relocatedFighters.Contains(fighter))
                        _remainingCombatValue += fighter.GetCombatValue();
            }

            string owner = _fleet.GetOwnerInstanceID();
            _generalBonus = PlanetaryAssaultResolver.GetLeadershipBonus(
                officers,
                OfficerRank.General,
                owner,
                _config.PlanetaryAssault
            );
            _regimentStrength += _regimentCount * _generalBonus;
            int admiral = BombardmentQueries.GetBombardmentLeadership(
                officers,
                OfficerRank.Admiral,
                owner
            );
            _bombardmentMultiplier = admiral / _config.Bombardment.AttackerLeadershipDivisor + 1;
        }
    }
}
