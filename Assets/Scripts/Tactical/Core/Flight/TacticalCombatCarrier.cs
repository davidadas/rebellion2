using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Random;

namespace Rebellion.Tactical
{
    /// <summary>
    /// Owns a carrier's launch queue, recovered squadrons, and reserved recovery berths.
    /// </summary>
    public sealed class TacticalCombatCarrier
    {
        private readonly Bay[] _bays;

        public CombatUnit Unit { get; }
        public int Occupied => _bays.Sum(bay => bay.Occupied);
        internal int CampaignReservations { get; set; }
        public int Reserved => CampaignReservations + _bays.Sum(bay => bay.Reserved);
        private bool HasFreeBerth =>
            CampaignReservations == 0 || Reserved < ((CapitalShip)Unit.Unit).StarfighterCapacity;
        public bool IsFullAndLaunched =>
            _bays.All(bay => bay.LaunchQueue.Count == 0)
            && (!HasFreeBerth || _bays.All(bay => !bay.HasSpace));
        public IReadOnlyList<CombatUnit> Docked =>
            _bays.SelectMany(bay => bay.LaunchQueue).ToArray();
        public IReadOnlyList<CombatUnit> Recovered =>
            _bays.SelectMany(bay => bay.Recovered).ToArray();
        public Vector3 HangarPosition =>
            Unit.IsBattleStation
                ? Unit.Position
                : new(Unit.Position.X, Unit.Position.Y - Unit.HalfHeight, Unit.Position.Z);
        public bool IsAvailable =>
            Unit.IsBattleStation
                ? Unit.IsAlive && Unit.Status == CombatUnitStatus.Active
                : Unit.IsTargetable;
        public event Action<TacticalCombatCarrier, CombatUnit> LaunchRequested;

        /// <summary>
        /// Creates the fighter operations state for one capital ship.
        /// </summary>
        /// <param name="unit">The carrier's tactical unit.</param>
        public TacticalCombatCarrier(CombatUnit unit)
        {
            Unit = unit ?? throw new ArgumentNullException(nameof(unit));
            if (unit.Unit is not CapitalShip ship)
                throw new ArgumentException("A carrier must be a capital ship.", nameof(unit));
            _bays = ship
                .Components.Items.OfType<StarfighterBay>()
                .Select(bay => new Bay(bay))
                .ToArray();
        }

        /// <summary>
        /// Leaves room for squadrons already assigned to this carrier outside the battle.
        /// </summary>
        /// <returns>An operational bay with an unreserved berth, if one exists.</returns>
        private Bay FindFreeBay() =>
            HasFreeBerth ? Array.Find(_bays, candidate => candidate.HasSpace) : null;

        /// <summary>
        /// Reserves an initial berth and schedules the first launch when a squadron enters the carrier.
        /// </summary>
        /// <param name="fighter">The initially docked squadron.</param>
        /// <param name="systemTime">The captured command time at attachment.</param>
        /// <param name="random">The encounter's shared launch-timing stream.</param>
        /// <returns>Whether the carrier has capacity for the squadron.</returns>
        public bool AddDocked(CombatUnit fighter, float systemTime, IRandomNumberProvider random)
        {
            Bay bay = FindFreeBay();
            if (bay == null)
                return false;

            bay.LaunchQueue.Add(fighter);
            fighter.CarrierID = Unit.InstanceID;
            fighter.Status = CombatUnitStatus.Docked;
            if (bay.NextLaunch == 0 || float.IsNaN(bay.NextLaunch))
                ScheduleLaunch(bay, systemTime, random);
            return true;
        }

        /// <summary>
        /// Schedules and requests launches from the front of the carrier's queue.
        /// </summary>
        /// <param name="systemTime">The command queue's elapsed whole seconds.</param>
        /// <param name="random">The battle's launch-timing stream.</param>
        public void Advance(float systemTime, IRandomNumberProvider random)
        {
            if (!IsAvailable)
                return;

            foreach (Bay bay in _bays)
            {
                if (bay.LaunchQueue.Count == 0 || !bay.Definition.IsOperational)
                    continue;
                if (bay.NextLaunch == 0 || float.IsNaN(bay.NextLaunch))
                {
                    ScheduleLaunch(bay, systemTime, random);
                    continue;
                }
                if (systemTime < bay.NextLaunch)
                    continue;
                LaunchRequested?.Invoke(this, bay.LaunchQueue[0]);
                if (bay.Occupied > 0)
                    ScheduleLaunch(bay, systemTime, random);
            }
        }

        /// <summary>
        /// Sets the next launch time for the bay.
        /// </summary>
        /// <param name="bay">The fighter bay being scheduled.</param>
        /// <param name="systemTime">The current battle time in seconds.</param>
        /// <param name="random">The battle random stream for the default delay.</param>
        private static void ScheduleLaunch(Bay bay, float systemTime, IRandomNumberProvider random)
        {
            double delay = bay.Definition.LaunchDelaySeconds ?? (5d + random.NextInt(0, 9));
            bay.NextLaunch = (float)(systemTime + delay);
        }

        /// <summary>
        /// Applies a launch command after checking that the squadron remains in the queue.
        /// </summary>
        /// <param name="fighter">The squadron being launched.</param>
        /// <returns>Whether the launch changed the squadron to active.</returns>
        public bool Launch(CombatUnit fighter)
        {
            if (!IsAvailable)
                return false;
            Bay bay = Array.Find(_bays, candidate => candidate.LaunchQueue.Contains(fighter));
            if (bay?.Definition.IsOperational != true)
                return false;

            bay.LaunchQueue.Remove(fighter);
            fighter.Position = GetBayPosition(bay);
            fighter.Status = CombatUnitStatus.Active;
            return true;
        }

        /// <summary>
        /// Converts the bay's local offset to a battlefield position.
        /// </summary>
        /// <param name="bay">The bay used by the squadron.</param>
        /// <returns>The launch position in world coordinates.</returns>
        private Vector3 GetBayPosition(Bay bay)
        {
            if (bay.Definition.Position is not { } offset)
                return HangarPosition;
            Vector3 forward = new(Unit.Heading.X, 0, Unit.Heading.Z);
            forward = forward.LengthSquared() > 0 ? Vector3.Normalize(forward) : Vector3.UnitZ;
            Vector3 right = new(forward.Z, 0, -forward.X);
            return Unit.Position + offset.X * right + offset.Y * Vector3.UnitY + offset.Z * forward;
        }

        /// <summary>
        /// Reserves a recovery berth before the recovery command enters the queue.
        /// </summary>
        /// <param name="fighter">The approaching squadron.</param>
        /// <returns>The recovery holding the berth, or null when no berth is available.</returns>
        internal Recovery ReserveRecovery(CombatUnit fighter)
        {
            if (!IsAvailable)
                return null;

            foreach (Bay candidate in _bays)
                if (candidate.Approaching.TryGetValue(fighter, out Recovery existing))
                    return existing;

            Bay bay = FindFreeBay();
            if (bay == null)
                return null;

            Recovery recovery = new(this, bay, fighter);
            bay.Approaching.Add(fighter, recovery);
            return recovery;
        }

        /// <summary>
        /// Moves an approaching squadron into the carrier after its recovery command.
        /// </summary>
        /// <param name="fighter">The squadron at the hangar entrance.</param>
        /// <returns>Whether the recovery was applied.</returns>
        public bool Recover(CombatUnit fighter)
        {
            if (!IsAvailable)
                return false;
            Bay bay = Array.Find(_bays, candidate => candidate.Approaching.ContainsKey(fighter));
            if (bay?.Definition.IsOperational != true)
                return false;

            bay.Approaching.Remove(fighter);
            bay.Recovered.Add(fighter);
            fighter.Status = CombatUnitStatus.Recovered;
            return true;
        }

        /// <summary>
        /// Releases an approaching or docked squadron when it is destroyed or reassigned.
        /// </summary>
        /// <param name="fighter">The departing squadron.</param>
        public void Detach(CombatUnit fighter)
        {
            foreach (Bay bay in _bays)
            {
                bay.Approaching.Remove(fighter);
                bay.LaunchQueue.Remove(fighter);
                bay.Recovered.Remove(fighter);
            }
        }

        /// <summary>
        /// Attaches a surviving squadron while the encounter result is assembled.
        /// </summary>
        /// <param name="fighter">The surviving squadron.</param>
        /// <returns>Whether this carrier accepted the squadron.</returns>
        public bool AttachSurvivor(CombatUnit fighter)
        {
            Bay bay =
                Array.Find(
                    _bays,
                    candidate =>
                        candidate.LaunchQueue.Contains(fighter)
                        || candidate.Recovered.Contains(fighter)
                        || candidate.Approaching.ContainsKey(fighter)
                ) ?? FindFreeBay();
            if (bay == null)
                return false;

            bay.Approaching.Remove(fighter);
            bay.LaunchQueue.Remove(fighter);
            if (!bay.Recovered.Contains(fighter))
                bay.Recovered.Add(fighter);
            fighter.CarrierID = Unit.InstanceID;
            fighter.Status = CombatUnitStatus.Docked;
            return true;
        }

        /// <summary>
        /// Removes all carrier-owned lists after their destruction consequences are applied.
        /// </summary>
        public void Clear()
        {
            foreach (Bay bay in _bays)
            {
                bay.LaunchQueue.Clear();
                bay.Recovered.Clear();
                bay.Approaching.Clear();
            }
        }

        /// <summary>
        /// Captures launch order and berth counters without consuming random draws.
        /// </summary>
        /// <returns>The carrier's saved state.</returns>
        internal ActiveBattle.CarrierState CaptureState() =>
            new()
            {
                UnitID = Unit.InstanceID,
                Bays = _bays
                    .Select(bay => new ActiveBattle.BayState
                    {
                        ComponentID = bay.Definition.ComponentID,
                        NextLaunch = bay.NextLaunch,
                        LaunchQueue = bay.LaunchQueue.ConvertAll(unit => unit.InstanceID),
                        Recovered = bay.Recovered.ConvertAll(unit => unit.InstanceID),
                        Recoveries = bay
                            .Approaching.Select(pair => new ActiveBattle.RecoveryState
                            {
                                FighterID = pair.Key.InstanceID,
                                Phase = pair.Value.Phase,
                                HoldsReservation = true,
                            })
                            .ToList(),
                    })
                    .ToList(),
            };

        /// <summary>
        /// Restores current berths and the session's index of assigned recovery carriers.
        /// </summary>
        /// <param name="state">The saved carrier state.</param>
        /// <param name="getUnit">Resolves identities into the loaded battle roster.</param>
        /// <param name="recoveries">The session's index by approaching or recovered fighter.</param>
        internal void RestoreState(
            ActiveBattle.CarrierState state,
            Func<string, CombatUnit> getUnit,
            Dictionary<CombatUnit, Recovery> recoveries
        )
        {
            foreach (ActiveBattle.BayState savedBay in state.Bays)
            {
                Bay bay = Array.Find(
                    _bays,
                    item => item.Definition.ComponentID == savedBay.ComponentID
                );
                if (bay == null)
                    throw new System.IO.InvalidDataException(
                        $"Unknown bay '{savedBay.ComponentID}' on carrier '{Unit.InstanceID}'."
                    );

                bay.NextLaunch = savedBay.NextLaunch;
                bay.LaunchQueue.AddRange(savedBay.LaunchQueue.Select(getUnit));
                bay.Recovered.AddRange(savedBay.Recovered.Select(getUnit));
                foreach (ActiveBattle.RecoveryState assignment in savedBay.Recoveries)
                {
                    CombatUnit fighter = getUnit(assignment.FighterID);
                    Recovery recovery = new(this, bay, fighter) { Phase = assignment.Phase };
                    if (assignment.HoldsReservation)
                        bay.Approaching.Add(fighter, recovery);
                    recoveries.Add(fighter, recovery);
                }
            }
        }

        /// <summary>
        /// Holds a single installed bay's independent queue and available berths.
        /// </summary>
        internal sealed class Bay
        {
            internal StarfighterBay Definition { get; }
            internal List<CombatUnit> LaunchQueue { get; } = new();
            internal List<CombatUnit> Recovered { get; } = new();
            internal Dictionary<CombatUnit, Recovery> Approaching { get; } = new();
            internal float NextLaunch { get; set; }
            internal int Occupied => LaunchQueue.Count + Recovered.Count;
            internal int Reserved => Occupied + Approaching.Count;
            internal bool HasSpace => Definition.IsOperational && Reserved < Definition.Capacity;

            /// <summary>
            /// Creates the per-bay launch and recovery state.
            /// </summary>
            /// <param name="definition">The installed fighter bay.</param>
            internal Bay(StarfighterBay definition) => Definition = definition;
        }

        internal sealed class Recovery
        {
            private readonly CombatUnit _fighter;
            private readonly Bay _bay;

            internal ActiveBattle.RecoveryPhase Phase { get; set; }

            public TacticalCombatCarrier Carrier { get; }
            internal string BayID => _bay.Definition.ComponentID;
            internal Vector3 ApproachPosition => Carrier.GetBayPosition(_bay);
            public bool IsAssigned => Phase != ActiveBattle.RecoveryPhase.Reserved;

            /// <summary>
            /// Records the fighter and carrier associated with one reserved berth.
            /// </summary>
            /// <param name="carrier">The carrier reserving a recovery berth.</param>
            /// <param name="bay">The installed bay supplying the berth.</param>
            /// <param name="fighter">The fighter squadron associated with the berth.</param>
            internal Recovery(TacticalCombatCarrier carrier, Bay bay, CombatUnit fighter)
            {
                Carrier = carrier;
                _bay = bay;
                _fighter = fighter;
            }

            /// <summary>
            /// Applies the queued carrier assignment so the fighter can approach.
            /// </summary>
            public void BeginApproach()
            {
                Phase = ActiveBattle.RecoveryPhase.Approaching;
                _fighter.CarrierID = Carrier.Unit.InstanceID;
            }

            /// <summary>
            /// Admits a landing when the assigned fighter is close enough to the hangar.
            /// </summary>
            /// <returns>Whether the landing command should be queued.</returns>
            public bool TryQueueLanding()
            {
                if (Phase != ActiveBattle.RecoveryPhase.Approaching)
                    return false;

                float distance = TacticalCombatGeometry.GetRecoveryDistance(
                    _fighter.Position,
                    ApproachPosition
                );
                // The original also admits a landing when the distance is NaN.
                if (distance >= 2)
                    return false;

                Phase = ActiveBattle.RecoveryPhase.LandingQueued;
                return true;
            }
        }
    }
}
