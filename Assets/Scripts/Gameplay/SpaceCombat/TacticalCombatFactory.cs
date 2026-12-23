using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Captures campaign rosters, command officers, and departure routes for isolated tactical encounters.
    /// </summary>
    public sealed class TacticalCombatFactory
    {
        private readonly GameRoot _game;
        private readonly SpaceCombatQueries _queries;
        private readonly Action<TacticalCombatSession> _attachAutomation;
        private readonly Func<LinearCongruentialRandomProvider> _createRandom;
        private readonly Func<DateTimeOffset> _localClock;
        private readonly Func<
            string,
            IRandomNumberProvider,
            Func<bool>,
            TacticalCombatAudio
        > _createAudio;
        private readonly IReadOnlyList<Starfighter> _starfighterTypes;

        /// <summary>
        /// Measures the battlefield from the deployment lines of the two sides.
        /// </summary>
        /// <param name="largestSide">The larger side's deployed unit count.</param>
        /// <returns>The distance across the battlefield in combat units.</returns>
        public static float GetBattleDepth(int largestSide) => 100 + 3 * largestSide;

        /// <summary>
        /// Creates the battle-entry boundary for the active campaign and combat audio banks.
        /// </summary>
        /// <param name="game">The active campaign graph.</param>
        /// <param name="createAudio">Creates the audio scheduler for the controlled faction.</param>
        /// <param name="queries">The campaign encounter and departure queries.</param>
        /// <param name="attachAutomation">Attaches the configured tactical AI after the encounter is constructed.</param>
        /// <param name="createRandom">An optional replay stream factory; live battles capture the entry clock.</param>
        /// <param name="localClock">The platform's local clock, acquired only when scenery first needs a random position.</param>
        /// <param name="starfighterTypes">The campaign's fighter roster, including undeployed designs.</param>
        public TacticalCombatFactory(
            GameRoot game,
            Func<string, IRandomNumberProvider, Func<bool>, TacticalCombatAudio> createAudio,
            SpaceCombatQueries queries,
            Action<TacticalCombatSession> attachAutomation,
            Func<LinearCongruentialRandomProvider> createRandom = null,
            Func<DateTimeOffset> localClock = null,
            IReadOnlyList<Starfighter> starfighterTypes = null
        )
        {
            this._game = game ?? throw new ArgumentNullException(nameof(game));
            _attachAutomation =
                attachAutomation ?? throw new ArgumentNullException(nameof(attachAutomation));
            _createRandom =
                createRandom
                ?? (
                    () =>
                        new LinearCongruentialRandomProvider(unchecked((uint)Environment.TickCount))
                );
            _localClock = localClock ?? (() => DateTimeOffset.Now);
            this._queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _createAudio = createAudio ?? throw new ArgumentNullException(nameof(createAudio));
            _starfighterTypes = starfighterTypes;
        }

        internal sealed class EncounterRoster
        {
            internal Planet Planet { get; }
            internal EncounterSide Attacker { get; }
            internal EncounterSide Defender { get; }
            internal IReadOnlyList<(
                BaseSceneNode Source,
                CombatSide Side,
                int Index
            )> Units { get; }
            internal IReadOnlyList<string> PersonnelHostIDs { get; }

            /// <summary>
            /// Captures the admitted encounter before any units are deployed.
            /// </summary>
            /// <param name="planet">The campaign planet where the battle takes place.</param>
            /// <param name="attacker">The force that entered as the attacker.</param>
            /// <param name="defender">The force that entered as the defender.</param>
            /// <param name="units">The participants and their assigned registration indexes.</param>
            /// <param name="personnelHostIDs">The ships carrying available officers.</param>
            internal EncounterRoster(
                Planet planet,
                EncounterSide attacker,
                EncounterSide defender,
                IReadOnlyList<(BaseSceneNode Source, CombatSide Side, int Index)> units,
                IReadOnlyList<string> personnelHostIDs
            )
            {
                Planet = planet;
                Attacker = attacker;
                Defender = defender;
                Units = units;
                PersonnelHostIDs = personnelHostIDs;
            }
        }

        internal sealed class EncounterSide
        {
            internal CombatSide Side { get; }
            internal int FactionIndex { get; }
            internal IReadOnlyList<Fleet> Fleets { get; }
            internal string OwnerID { get; }
            internal int LastRegistrationIndex { get; private set; }

            /// <summary>
            /// Captures one faction and starts its tactical registration range.
            /// </summary>
            /// <param name="side">The side identified by the encounter.</param>
            /// <param name="ownerID">The campaign faction taking this side.</param>
            /// <param name="factionIndex">The encounter's registration slot for this faction.</param>
            /// <param name="fleets">The campaign fleets participating on this side.</param>
            internal EncounterSide(
                CombatSide side,
                string ownerID,
                int factionIndex,
                IReadOnlyList<Fleet> fleets
            )
            {
                Side = side;
                OwnerID = ownerID;
                FactionIndex = factionIndex;
                Fleets = fleets;
                LastRegistrationIndex = factionIndex * 1000000;
            }

            /// <summary>
            /// Reserves the next index in this faction's registration range.
            /// </summary>
            /// <returns>The reserved tactical index.</returns>
            internal int ReserveRegistrationIndex() => ++LastRegistrationIndex;
        }

        /// <summary>
        /// Checks whether a pending campaign decision has a deployable roster.
        /// </summary>
        /// <param name="decision">The pending campaign encounter to prepare.</param>
        /// <param name="roster">The validated roster when the pending decision admits a battle.</param>
        /// <returns>Whether the decision and all its tactical data passed admission.</returns>
        internal bool TryPrepare(SpaceCombatDecision decision, out EncounterRoster roster)
        {
            roster = null;
            if (decision == null)
                return false;
            try
            {
                roster = Prepare(decision);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>
        /// Deploys an admitted roster for local tactical combat.
        /// </summary>
        /// <param name="roster">The validated roster captured for this encounter.</param>
        /// <returns>The detached battle state and its tactical session.</returns>
        internal (ActiveBattle Battle, TacticalCombatSession Session) Create(
            EncounterRoster roster
        ) => CreateCore(roster, null, null, null);

        /// <summary>
        /// Deploys an admitted roster for synchronized tactical combat.
        /// </summary>
        /// <param name="roster">The validated roster captured for this encounter.</param>
        /// <param name="seed">The authoritative simulation seed.</param>
        /// <param name="scenerySeed">The separately captured presentation seed.</param>
        /// <param name="isReplica">Whether the session is a passive view of the host battle.</param>
        /// <returns>The detached battle state and its configured tactical session.</returns>
        internal (ActiveBattle Battle, TacticalCombatSession Session) Create(
            EncounterRoster roster,
            uint seed,
            uint scenerySeed,
            bool isReplica
        )
        {
            if (string.IsNullOrWhiteSpace(_game.LocalPlayerFactionID))
                throw new InvalidOperationException(
                    "Network combat requires an admitted local faction."
                );
            (ActiveBattle battle, TacticalCombatSession session) = CreateCore(
                roster,
                seed,
                scenerySeed,
                _game.LocalPlayerFactionID
            );
            if (isReplica)
                session.ConfigureSynchronizedReplica();
            else
                session.ConfigureSynchronizedAuthority();
            return (battle, session);
        }

        /// <summary>
        /// Rebuilds tactical execution around the saved participant objects and pending work.
        /// </summary>
        /// <param name="roster">The campaign roster resolved from the saved identities.</param>
        /// <param name="battle">The saved encounter.</param>
        /// <returns>The encounter ready to present in its paused state.</returns>
        internal TacticalCombatSession Resume(EncounterRoster roster, ActiveBattle battle)
        {
            ActiveBattle.ResumeState state = battle.Resume;
            Dictionary<string, CombatUnit> byID = battle.Combatants.ToDictionary(
                unit => unit.InstanceID,
                StringComparer.Ordinal
            );
            CombatUnit GetUnit(string id) => id == null ? null : byID[id];

            LinearCongruentialRandomProvider random = new(state.RandomState);
            TacticalCombatSession session = new TacticalCombatSession(
                battle,
                Array.Empty<TacticalCombatGroup>(),
                TacticalCombatSide.RestoreState(
                    state.Sides[(int)CombatSide.Attacker],
                    roster.Attacker.FactionIndex,
                    GetUnit
                ),
                TacticalCombatSide.RestoreState(
                    state.Sides[(int)CombatSide.Defender],
                    roster.Defender.FactionIndex,
                    GetUnit
                ),
                state.PlayerSide,
                state.BattleDepth,
                random,
                _attachAutomation,
                _createAudio,
                new TacticalCombatSceneryRandom(
                    random,
                    () => TacticalCombatSeed.FromClock(_localClock()),
                    state.ScenerySeed
                ),
                personnelHostInstanceIDs: state.PersonnelHostIDs
            );
            ReserveCampaignBerths(roster, session);
            return session;
        }

        /// <summary>
        /// Resolves campaign participants in the order used for tactical registration.
        /// </summary>
        /// <param name="decision">The pending campaign encounter to prepare.</param>
        /// <returns>The roster and its resolved authored data.</returns>
        private EncounterRoster Prepare(SpaceCombatDecision decision)
        {
            Planet planet =
                _queries.ResolveCombatPlanet(decision)
                ?? throw new InvalidOperationException("The combat system is unavailable.");
            if (
                !SpaceCombatQueries.TryResolveBattleFactions(
                    _game.GetFactions(),
                    decision.AttackerOwnerInstanceID,
                    decision.DefenderOwnerInstanceID,
                    out var factions
                )
            )
                throw new InvalidDataException(
                    "Tactical deployment requires two campaign factions."
                );
            int attackerIndex =
                factions.First.InstanceID == decision.AttackerOwnerInstanceID ? 0 : 1;
            EncounterSide attacker = new(
                CombatSide.Attacker,
                decision.AttackerOwnerInstanceID,
                attackerIndex,
                _queries.GetFleets(decision.AttackerFleetInstanceIDs)
            );
            EncounterSide defender = new(
                CombatSide.Defender,
                decision.DefenderOwnerInstanceID,
                1 - attackerIndex,
                _queries.GetFleets(decision.DefenderFleetInstanceIDs)
            );
            Dictionary<string, EncounterSide> sidesByOwner = new(StringComparer.Ordinal)
            {
                { attacker.OwnerID, attacker },
                { defender.OwnerID, defender },
            };
            if (attacker.FactionIndex == defender.FactionIndex)
                throw new InvalidDataException(
                    "Opposing factions require distinct tactical registration indexes."
                );
            List<string> personnelHostInstanceIDs = new();
            List<(BaseSceneNode Source, CombatSide Side, int Index)> units = new();
            CapitalShip construction = GetConstructionStation(planet);
            EncounterSide constructionSide = null;
            if (construction?.OwnerInstanceID != null)
                sidesByOwner.TryGetValue(construction.OwnerInstanceID, out constructionSide);
            int constructionIndex = 0;
            foreach (Fleet fleet in planet.GetChildren<Fleet>())
            {
                if (
                    fleet.Movement != null
                    || !sidesByOwner.TryGetValue(fleet.OwnerInstanceID, out EncounterSide fleetSide)
                )
                    continue;
                CapitalShip[] ships = SpaceCombatQueries
                    .GetActiveCapitalShips(fleet)
                    .OrderBy(ship => ship.CanDestroyPlanets)
                    .ToArray();
                foreach (CapitalShip ship in ships)
                    RegisterUnit(ship, fleetSide, fleetSide.ReserveRegistrationIndex());
                if (constructionSide != null)
                    constructionIndex = constructionSide.ReserveRegistrationIndex();
                foreach (CapitalShip ship in ships)
                {
                    foreach (
                        Starfighter fighter in ship.GetChildren<Starfighter>()
                            .Where(SpaceCombatQueries.IsActiveStarfighter)
                    )
                    {
                        EncounterSide fighterSide = GetFactionSide(fighter.OwnerInstanceID);
                        RegisterUnit(fighter, fighterSide, fighterSide.ReserveRegistrationIndex());
                    }
                    foreach (Officer officer in ship.GetChildren<Officer>())
                    {
                        if (((IMovable)officer).GetTransitMovement() != null)
                            continue;
                        GetFactionSide(officer.OwnerInstanceID).ReserveRegistrationIndex();
                        personnelHostInstanceIDs.Add(ship.InstanceID);
                    }
                    foreach (
                        ISceneNode payload in ship.GetChildren<SpecialForces>()
                            .Cast<ISceneNode>()
                            .Concat(ship.GetChildren<Regiment>())
                    )
                        GetFactionSide(payload.OwnerInstanceID).ReserveRegistrationIndex();
                }
            }
            foreach (
                Starfighter fighter in SpaceCombatQueries.GetActivePlanetStarfighters(planet, null)
            )
            {
                EncounterSide fighterSide = GetFactionSide(fighter.OwnerInstanceID);
                RegisterUnit(fighter, fighterSide, fighterSide.ReserveRegistrationIndex());
            }
            if (constructionIndex != 0)
                RegisterUnit(construction, constructionSide, constructionIndex);

            return new EncounterRoster(planet, attacker, defender, units, personnelHostInstanceIDs);

            EncounterSide GetFactionSide(string ownerID)
            {
                if (ownerID != null && sidesByOwner.TryGetValue(ownerID, out EncounterSide side))
                    return side;
                throw new InvalidDataException(
                    $"A tactical participant belongs to an unregistered faction '{ownerID}'."
                );
            }

            void RegisterUnit(BaseSceneNode unit, EncounterSide side, int index)
            {
                units.Add((unit, side.Side, index));
            }
        }

        /// <summary>
        /// Deploys the validated roster and initializes the isolated battle clock.
        /// </summary>
        /// <param name="roster">The validated participants and admission state.</param>
        /// <param name="seed">The explicit simulation seed, when supplied.</param>
        /// <param name="scenerySeed">The explicit presentation seed, when supplied.</param>
        /// <param name="localFactionID">The peer's locally controlled faction, when supplied.</param>
        /// <returns>The detached battle state and its initialized session.</returns>
        private (ActiveBattle Battle, TacticalCombatSession Session) CreateCore(
            EncounterRoster roster,
            uint? seed,
            uint? scenerySeed,
            string localFactionID
        )
        {
            Planet planet = roster.Planet;
            ActiveBattle battle = new()
            {
                Kind = BattleKind.Space,
                PlanetInstanceID = planet.InstanceID,
                AttackingFactionIDs = { roster.Attacker.OwnerID },
                DefendingFactionIDs = { roster.Defender.OwnerID },
            };
            Dictionary<string, CombatUnit> byID = new(StringComparer.Ordinal);
            List<CombatUnit>[] rosters = { new(), new() };
            foreach (var participant in roster.Units)
            {
                CombatUnit unit = battle.AddCombatant(participant.Source);
                if (participant.Source is CapitalShip ship)
                {
                    unit.HasPlanetaryProtection = HasPlanetaryProtection(ship, planet);
                    unit.PayloadCount =
                        ship.GetChildren<Officer>().Count
                        + ship.GetChildren<Regiment>().Count
                        + ship.GetChildren<SpecialForces>().Count;
                }
                TacticalCombatDeployment.InitializeUnit(unit, participant.Side, participant.Index);
                rosters[(int)participant.Side].Add(unit);
                byID.Add(unit.InstanceID, unit);
            }

            int maxDeployedCount = 0;
            foreach (List<CombatUnit> sideUnits in rosters)
            {
                sideUnits.Sort(CompareUnitRegistration);
                int deployedCount = sideUnits.Count(unit =>
                    !unit.IsBattleStation && unit.Status == CombatUnitStatus.Active
                );
                maxDeployedCount = Math.Max(maxDeployedCount, deployedCount);
            }
            float depth = GetBattleDepth(maxDeployedCount);
            List<TacticalCombatGroup> groups = new();
            TacticalCombatSide[] sides = new TacticalCombatSide[2];
            CombatSide playerSide =
                roster.Attacker.OwnerID == (localFactionID ?? _game.Summary.PlayerFactionID)
                    ? CombatSide.Attacker
                    : CombatSide.Defender;
            for (int side = 0; side < 2; side++)
            {
                EncounterSide entry = side == 0 ? roster.Attacker : roster.Defender;
                EncounterSide opposingEntry = side == 0 ? roster.Defender : roster.Attacker;
                List<CombatUnit> sideUnits = rosters[side];
                Vector3 forward = new(0, 0, entry.FactionIndex == 0 ? 1 : -1);
                TacticalCombatDeployment.PlaceUnits(sideUnits, forward, depth);
                (Officer admiral, Officer commander) = SpaceCombatLeadership.GetCommandOfficers(
                    entry.Fleets,
                    planet,
                    entry.OwnerID
                );
                SpaceCombatWithdrawalPlan withdrawal = _queries.GetWithdrawalPlan(
                    entry.Fleets,
                    planet,
                    entry.OwnerID
                );
                string destinationID = withdrawal.GetRetreatPlanetInstanceID();
                Planet destination =
                    destinationID == null
                        ? null
                        : _game.GetSceneNodeByInstanceID<Planet>(destinationID);
                int distance = destination == null ? 0 : (int)planet.GetRawDistanceTo(destination);
                int departureSeconds =
                    distance == 0
                        ? 0
                        : Math.Max(
                            (int)(
                                (int)(distance / _game.Config.Movement.DistanceDivisor)
                                * (long)_game.Config.Combat.SpaceCombat.WithdrawalDistancePercent
                                / 100
                            ),
                            1
                        );
                sides[side] = new TacticalCombatSide(
                    entry.Side,
                    entry.FactionIndex,
                    forward,
                    withdrawal.CanWithdraw,
                    departureSeconds * 1000,
                    GetRetreatRatio(entry, opposingEntry, planet),
                    FindOfficerHost(admiral, byID),
                    FindOfficerHost(commander, byID),
                    admiral?.GetEffectiveRating(SkillRating.Leadership) ?? 0,
                    commander?.GetEffectiveRating(SkillRating.Combat) ?? 0,
                    entry.Side != playerSide
                );
                foreach (CombatUnit unit in sideUnits)
                    unit.CommandBudget = sides[side].GetCommandBudget(unit.IsFighter);
                int groupIndex = entry.LastRegistrationIndex;
                List<string> fighterOrder =
                    _starfighterTypes == null
                        ? null
                        : SpaceCombatQueries.GetFighterTypeOrder(
                            _starfighterTypes,
                            sideUnits.Select(unit => unit.Unit).OfType<Starfighter>(),
                            entry.OwnerID
                        );
                TacticalCombatDeployment.CreateGroups(
                    sideUnits,
                    groups,
                    forward,
                    groupIndex,
                    fighterOrder
                );
            }
            groups.Sort(CompareGroupRegistration);
            LinearCongruentialRandomProvider random = seed.HasValue
                ? new LinearCongruentialRandomProvider(seed.Value)
                : _createRandom();
            TacticalCombatSession session = new TacticalCombatSession(
                battle,
                groups,
                sides[0],
                sides[1],
                playerSide,
                depth,
                random,
                _attachAutomation,
                _createAudio,
                new TacticalCombatSceneryRandom(
                    random,
                    () =>
                        scenerySeed.HasValue
                            ? unchecked((int)scenerySeed.Value)
                            : TacticalCombatSeed.FromClock(_localClock())
                ),
                personnelHostInstanceIDs: roster.PersonnelHostIDs
            );
            ReserveCampaignBerths(roster, session);
            return (battle, session);
        }

        /// <summary>
        /// Rebuilds noncombat bay reservations from campaign orders on entry and resume.
        /// </summary>
        /// <param name="roster">The participating campaign units.</param>
        /// <param name="session">The battle receiving the reservations.</param>
        private static void ReserveCampaignBerths(
            EncounterRoster roster,
            TacticalCombatSession session
        )
        {
            foreach (var entry in roster.Units)
            {
                if (entry.Source is not CapitalShip ship)
                    continue;
                int reserved = ship.StarfighterCapacity - ship.GetExcessStarfighterCapacity();
                foreach (Starfighter fighter in ship.GetChildren<Starfighter>())
                    if (SpaceCombatQueries.IsActiveStarfighter(fighter))
                        reserved--;
                if (reserved > 0)
                    session.ReserveCampaignBerths(ship.InstanceID, reserved);
            }
        }

        /// <summary>
        /// Finds the station currently being produced by the system's capital-ship manufacturing lane.
        /// </summary>
        /// <param name="planet">The encounter's system.</param>
        /// <returns>The active incomplete station, or null when the lane is producing another unit.</returns>
        private static CapitalShip GetConstructionStation(Planet planet)
        {
            if (
                planet
                    .GetManufacturingQueue()
                    .TryGetValue(ManufacturingType.Ship, out List<IManufacturable> queue)
                && queue.Count > 0
                && queue[0] is CapitalShip ship
                && ship.CanDestroyPlanets
                && ship.ManufacturingStatus == ManufacturingStatus.Building
            )
                return ship;
            return null;
        }

        /// <summary>
        /// Preserves the tactical entry rule that any completed local generator protecting the
        /// station type shields the planet destroyer, independently of campaign blockade ownership.
        /// </summary>
        /// <param name="ship">The planet-destroying ship entering combat.</param>
        /// <param name="planet">The encounter planet whose protection is inspected.</param>
        /// <returns>Whether a completed local generator protects the ship type.</returns>
        private static bool HasPlanetaryProtection(CapitalShip ship, Planet planet)
        {
            if (ship?.CanDestroyPlanets != true)
                return false;
            return planet
                .GetChildren<Building>()
                .Any(facility =>
                    facility.ManufacturingStatus == ManufacturingStatus.Complete
                    && facility.Movement == null
                    && facility.ProtectedUnitTypeIDs?.Contains(ship.TypeID) == true
                );
        }

        /// <summary>
        /// Finds the captured active carrier that hosts a selected command officer.
        /// </summary>
        /// <param name="officer">The selected command officer.</param>
        /// <param name="units">The captured unit index.</param>
        /// <returns>The hosting unit, or null for a ground-based or absent officer.</returns>
        private static CombatUnit FindOfficerHost(
            Officer officer,
            IReadOnlyDictionary<string, CombatUnit> units
        )
        {
            string carrierID = officer?.GetParentOfType<CapitalShip>()?.InstanceID;
            return carrierID != null && units.TryGetValue(carrierID, out CombatUnit carrier)
                ? carrier
                : null;
        }

        /// <summary>
        /// Calculates the strategic retreat threshold for a defended friendly system.
        /// </summary>
        /// <param name="side">The side being assessed.</param>
        /// <param name="opposingSide">The opposing side whose fleets supply the comparison.</param>
        /// <param name="planet">The battle system.</param>
        /// <returns>The strategic controller's threshold, bounded above by nine tenths.</returns>
        private float GetRetreatRatio(EncounterSide side, EncounterSide opposingSide, Planet planet)
        {
            if (
                planet.OwnerInstanceID != side.OwnerID
                || !SpaceCombatQueries.GetActivePlanetStarfighters(planet, side.OwnerID).Any()
            )
                return 0.9f;
            if (
                planet.IsHeadquarters
                && _game.GetFactionByOwnerInstanceID(side.OwnerID)?.Settings.Headquarters.IsMobile
                    == true
            )
                return 0;
            if (
                _game.Config.Combat.SpaceCombat.DefendedPlanetRetreatRatios.TryGetValue(
                    planet.InstanceID,
                    out float ratio
                )
            )
                return Math.Min(ratio, 0.9f);
            int own = GetStrategicFleetAttack(side.Fleets);
            int opposing = GetStrategicFleetAttack(opposingSide.Fleets);
            return Math.Min(opposing > 0 ? (float)own / opposing : own, 0.9f);
        }

        /// <summary>
        /// Calculates the entry fleet weapon assessment used by strategic retreat selection.
        /// </summary>
        /// <param name="fleets">The assessed fleets.</param>
        /// <returns>The summed integer attack assessment.</returns>
        private static int GetStrategicFleetAttack(IReadOnlyList<Fleet> fleets)
        {
            int total = 0;
            foreach (Fleet fleet in fleets)
            foreach (CapitalShip ship in SpaceCombatQueries.GetActiveCapitalShips(fleet))
            {
                if (!ship.CanDestroyPlanets)
                {
                    int bestScore = 0;
                    int bestStrength = 0;
                    foreach (TacticalWeaponArc arc in CapitalShip.WeaponArcs)
                    {
                        int turbo = ship.GetWeaponStrength(HardpointWeaponType.Turbolaser, arc);
                        int ion = ship.GetWeaponStrength(HardpointWeaponType.IonCannon, arc);
                        int laser = ship.GetWeaponStrength(HardpointWeaponType.LaserCannon, arc);
                        int score = (turbo + ion) * 100 + laser * 100 / 6;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestStrength = turbo + ion + laser;
                        }
                    }
                    if (bestStrength > 0 && ship.WeaponRecharge > 0)
                    {
                        int baseScore = ship.WeaponRecharge * bestScore / bestStrength;
                        var components = new SpaceCombatComponentDamage(
                            ship.Components,
                            detached: false
                        );
                        int damage =
                            ship.WeaponRecharge
                            * components.GetLevel(TacticalShipSystem.Weapons)
                            / 4;
                        total = unchecked(
                            total + baseScore * (ship.WeaponRecharge - damage) / ship.WeaponRecharge
                        );
                    }
                }
                foreach (
                    Starfighter fighter in ship.GetChildren<Starfighter>()
                        .Where(SpaceCombatQueries.IsActiveStarfighter)
                )
                {
                    int strength = fighter.IonCannon + fighter.LaserCannon;
                    if (strength == 0)
                        continue;
                    int score = fighter.IonCannon * 100 + fighter.LaserCannon * 100 / 6;
                    int full = score * fighter.MaxSquadronSize / strength;
                    total = unchecked(
                        total + full * fighter.CurrentSquadronSize / fighter.MaxSquadronSize
                    );
                }
            }
            return total;
        }

        /// <summary>
        /// Orders captured units by their unique shared battle registration identifier.
        /// </summary>
        /// <param name="first">The first unit.</param>
        /// <param name="second">The second unit.</param>
        /// <returns>The registration comparison.</returns>
        private static int CompareUnitRegistration(CombatUnit first, CombatUnit second) =>
            first.Index.CompareTo(second.Index);

        /// <summary>
        /// Orders groups by their shared battle registration identifier.
        /// </summary>
        /// <param name="first">The first group.</param>
        /// <param name="second">The second group.</param>
        /// <returns>The registration comparison.</returns>
        private static int CompareGroupRegistration(
            TacticalCombatGroup first,
            TacticalCombatGroup second
        ) => first.ID.CompareTo(second.ID);
    }
}
