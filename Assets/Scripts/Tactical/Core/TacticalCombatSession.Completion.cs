using System;
using System.Collections.Generic;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        /// <summary>
        /// Starts the terminal assessment once active movement and object counting find an inactive faction.
        /// </summary>
        private void CheckCompletion()
        {
            if (_completionStarted)
                return;
            TacticalCombatForceAssessment first = CaptureForceAssessment(_sides[0]);
            TacticalCombatForceAssessment second = CaptureForceAssessment(_sides[1]);
            TacticalCombatForceAssessment alliance = _sides[0].FactionIndex == 0 ? first : second;
            TacticalCombatForceAssessment empire = _sides[0].FactionIndex == 1 ? first : second;
            if (
                !_ending.TryBegin(
                    alliance,
                    empire,
                    BattleStation?.IsOperational == true,
                    BattleStation?.HasDeparted == true
                )
            )
                return;
            if (_synchronizationAuthority)
            {
                CombatSide remote =
                    PlayerSide == CombatSide.Attacker ? CombatSide.Defender : CombatSide.Attacker;
                AnnounceEnding(remote);
            }
            AnnounceEnding(PlayerSide);
            AssignSurvivors();
            _completionStarted = true;
            bool attacker =
                first.ActiveCount != 0
                || BattleStation?.Unit.Side == CombatSide.Attacker && BattleStation.IsOperational;
            bool defender =
                second.ActiveCount != 0
                || BattleStation?.Unit.Side == CombatSide.Defender && BattleStation.IsOperational;
            Winner =
                attacker == defender ? SpaceCombatResult.BattleOutcome.Draw
                : attacker ? SpaceCombatResult.BattleOutcome.Attacker
                : SpaceCombatResult.BattleOutcome.Defender;
            _outcomes[0] = GetEndingOutcome(CombatSide.Attacker, attacker);
            _outcomes[1] = GetEndingOutcome(CombatSide.Defender, defender);
        }

        /// <summary>
        /// Requests the terminal cue for the indicated faction.
        /// </summary>
        /// <param name="recipient">The faction side receiving the terminal notification.</param>
        private void AnnounceEnding(CombatSide recipient)
        {
            string cue = _ending.GetTerminalVoice(GetSide(recipient).FactionIndex);
            if (cue != null)
                EnqueueFactionVoice(recipient, cue);
        }

        /// <summary>
        /// Counts active-root members separately from ordinary roster participation and completed departures.
        /// </summary>
        /// <param name="side">The faction whose withdrawal and object facts are captured.</param>
        /// <returns>The immutable terminal assessment.</returns>
        private TacticalCombatForceAssessment CaptureForceAssessment(TacticalCombatSide side)
        {
            int active = 0;
            bool stillActive = false;
            bool departed = false;
            foreach (CombatUnit unit in _units)
            {
                if (unit.Side != side.Side || unit.IsBattleStation)
                    continue;
                if (unit.IsEngaged)
                    active++;
                stillActive |=
                    unit.Status
                        is CombatUnitStatus.Active
                            or CombatUnitStatus.PreparingHyperspace
                            or CombatUnitStatus.EnteringHyperspace
                            or CombatUnitStatus.AwaitingWithdrawal;
                departed |= unit.Status == CombatUnitStatus.Withdrawn;
            }
            int withdrawalState = side.WithdrawalPhase.HasValue
                ? (int)side.WithdrawalPhase.Value
                : 0;
            return new TacticalCombatForceAssessment(
                active,
                withdrawalState,
                stillActive,
                departed
            );
        }

        /// <summary>
        /// Gets the resolved side outcome captured when active combat ended.
        /// </summary>
        /// <param name="side">The requested encounter side.</param>
        /// <returns>The side's resolved participation outcome.</returns>
        public SpaceCombatResult.SideOutcome GetOutcome(CombatSide side) => _outcomes[(int)side];

        /// <summary>
        /// Captures final losses, component damage, recovery assignments, and actual departures without mutating campaign units.
        /// </summary>
        /// <returns>The completed encounter's unit outcomes.</returns>
        public SpaceCombatResult CaptureResult()
        {
            if (!IsComplete)
                throw new InvalidOperationException("The tactical encounter has not completed.");

            SpaceCombatResult result = new()
            {
                Winner = Winner,
                AttackerOutcome = _outcomes[0],
                DefenderOutcome = _outcomes[1],
                IterationsCompleted = unchecked((int)(_scheduler?.Progress ?? 0)),
            };
            foreach (CombatUnit unit in _units)
            {
                if (HasDeparted(unit))
                {
                    result.WithdrawnUnits.Add(unit.Unit);
                    result.WithdrawnUnitInstanceIDs.Add(unit.InstanceID);
                }

                if (unit.Unit is CapitalShip ship)
                {
                    result.ShipDamage.Add(
                        new ShipDamageResult
                        {
                            Ship = ship,
                            ShipInstanceID = unit.InstanceID,
                            HullBefore = (int)unit.InitialHull,
                            HullAfter = GetCapitalResultHull(unit),
                            ComponentDamage = CaptureComponentHealth(
                                ship.GetInstalledComponents(),
                                isStarfighter: false
                            ),
                        }
                    );
                }
                else if (unit.Unit is Starfighter fighter)
                {
                    CombatUnit carrier = unit.Status
                        is CombatUnitStatus.Docked
                            or CombatUnitStatus.Recovered
                        ? GetUnit(unit.CarrierID)
                        : null;
                    result.FighterLosses.Add(
                        new FighterLossResult
                        {
                            Fighter = fighter,
                            FighterInstanceID = unit.InstanceID,
                            SquadsBefore = unit.InitialSquadronSize,
                            SquadsAfter = GetFighterResultCount(unit),
                            ComponentDamage = CaptureComponentHealth(
                                fighter.Components.EnumerateComponents(),
                                isStarfighter: true
                            ),
                        }
                    );
                    result.FighterRecovery.Add(
                        new FighterRecoveryResult
                        {
                            Fighter = fighter,
                            FighterInstanceID = unit.InstanceID,
                            Carrier = carrier?.Unit as CapitalShip,
                            CarrierInstanceID =
                                carrier?.Unit is CapitalShip ? carrier.InstanceID : null,
                        }
                    );
                }
            }
            return result;
        }

        /// <summary>
        /// Captures the final health of parts that can take damage, including parts repaired in battle.
        /// </summary>
        /// <param name="parts">The participant's installed parts.</param>
        /// <param name="isStarfighter">Whether the parts belong to a fighter squadron.</param>
        /// <returns>The final durable and battle-only component state.</returns>
        private static ComponentDamageResult[] CaptureComponentHealth(
            IEnumerable<ShipComponent> parts,
            bool isStarfighter
        )
        {
            List<ComponentDamageResult> health = null;
            foreach (ShipComponent part in parts)
                if (!string.IsNullOrEmpty(part.ComponentID) && part.CanBeDisabled(isStarfighter))
                    (health ??= new()).Add(
                        new ComponentDamageResult
                        {
                            ComponentID = part.ComponentID,
                            CurrentHealth = part.CurrentHealth ?? part.Health,
                        }
                    );
            return health?.ToArray();
        }

        /// <summary>
        /// Captures hull for campaign import, retaining at least one point for a non-destroyed ordinary ship.
        /// Battle stations export their separate stored hull pool directly.
        /// </summary>
        /// <param name="unit">The capital ship whose final tactical state is being captured.</param>
        /// <returns>The truncated hull count carried into the campaign result.</returns>
        private static int GetCapitalResultHull(CombatUnit unit)
        {
            float hull = unit.Hull;
            if (unit.IsBattleStation)
                return TruncateResultCount(hull);
            if (unit.Status == CombatUnitStatus.Destroyed)
                return 0;
            return TruncateResultCount(hull < 1 ? 1 : hull);
        }

        /// <summary>
        /// Captures squadron strength from the retained participation state and final hull pool.
        /// </summary>
        /// <param name="unit">The fighter squadron whose final tactical state is being captured.</param>
        /// <returns>Zero for a destroyed squadron, or its truncated count with a zero count replaced by one.</returns>
        private static int GetFighterResultCount(CombatUnit unit)
        {
            if (unit.Status == CombatUnitStatus.Destroyed)
                return 0;
            int count = TruncateResultCount((double)unit.Hull / 8);
            return count == 0 ? 1 : count;
        }

        /// <summary>
        /// Truncates a final pool through a signed 64-bit count before retaining its low 32 bits.
        /// Nonfinite and out-of-range values carry a zero low word.
        /// </summary>
        /// <param name="value">The final hull or squadron count before integer conversion.</param>
        /// <returns>The low 32 bits of the truncated count.</returns>
        private static int TruncateResultCount(double value)
        {
            if (
                double.IsNaN(value)
                || value < -9223372036854775808d
                || value >= 9223372036854775808d
            )
                return 0;
            return unchecked((int)(long)value);
        }

        /// <summary>
        /// Checks whether a unit or its recovered carrier completed departure.
        /// </summary>
        /// <param name="unit">The surviving encounter unit.</param>
        /// <returns>Whether its final campaign location must follow a departure route.</returns>
        public bool HasDeparted(CombatUnit unit)
        {
            CombatUnit carrier =
                unit.IsFighter
                && unit.Status is CombatUnitStatus.Docked or CombatUnitStatus.Recovered
                    ? GetUnit(unit.CarrierID)
                    : null;
            return _departed.Contains(carrier ?? unit);
        }

        /// <summary>
        /// Captures whether an inactive side departed or lost all active forces.
        /// </summary>
        /// <param name="side">The resolved side.</param>
        /// <param name="active">Whether active units remain.</param>
        /// <returns>The resolved side outcome.</returns>
        private SpaceCombatResult.SideOutcome GetEndingOutcome(CombatSide side, bool active)
        {
            if (active)
                return SpaceCombatResult.SideOutcome.Active;
            foreach (CombatUnit unit in _departed)
                if (unit.Side == side)
                    return SpaceCombatResult.SideOutcome.Withdrawn;
            return SpaceCombatResult.SideOutcome.Destroyed;
        }

        /// <summary>
        /// Assigns open berths to retained fighters, then uses the eligible station.
        /// </summary>
        /// <param name="side">The faction reallocating provisional berths, or null for the initial assignment.</param>
        private void AssignSurvivors(CombatSide? side = null)
        {
            _directCommandsSuspended = true;
            bool[] carrierDependentSurvivors = new bool[_sides.Length];
            foreach (CombatUnit fighter in _registeredMobileUnits)
            {
                if ((side.HasValue && fighter.Side != side.Value) || !NeedsSurvivorBerth(fighter))
                    continue;

                carrierDependentSurvivors[(int)fighter.Side] = true;
                AssignSurvivor(fighter, provisional: !side.HasValue);
            }

            foreach (CombatUnit fighter in _registeredMobileUnits)
            {
                if (
                    !fighter.IsFighter
                    || (side.HasValue && fighter.Side != side.Value)
                    || !(
                        fighter.IsActiveDisplayObject
                        || fighter.Status
                            is CombatUnitStatus.Docked
                                or CombatUnitStatus.Recovered
                                or CombatUnitStatus.Withdrawn
                    )
                )
                    continue;
                if (
                    (side.HasValue || carrierDependentSurvivors[(int)fighter.Side])
                    && fighter.Status is CombatUnitStatus.Docked or CombatUnitStatus.Recovered
                )
                    continue;
                AssignSurvivor(fighter, provisional: !side.HasValue);
            }
        }

        /// <summary>
        /// Checks whether battle damage left an airborne squadron unable to travel after combat.
        /// </summary>
        /// <param name="fighter">The potential recovery candidate.</param>
        /// <returns>True when a damaged squadron needs a berth to travel.</returns>
        private static bool NeedsSurvivorBerth(CombatUnit fighter) =>
            fighter.IsTargetable
            && fighter.Unit is Starfighter squadron
            && squadron.GetOperationalHyperdrive() <= 0
            && TacticalCombatDamage.GetDamage(fighter, TacticalShipSystem.Hyperdrive) > 0;

        /// <summary>
        /// Reassigns provisional berths when a late component change leaves a squadron without a drive.
        /// </summary>
        private void ReconcileSurvivorBerths()
        {
            bool[] reassign = new bool[_sides.Length];
            foreach (CombatUnit fighter in _registeredMobileUnits)
                if (NeedsSurvivorBerth(fighter))
                    reassign[(int)fighter.Side] = true;

            foreach (CombatUnit fighter in _registeredMobileUnits)
            {
                if (
                    fighter.ProvisionalRecoveryStatus is not { } previousStatus
                    || !reassign[(int)fighter.Side]
                    || !fighter.IsAlive
                    || fighter.Status != CombatUnitStatus.Docked
                )
                    continue;
                _carriers[fighter.CarrierID].Detach(fighter);
                fighter.CarrierID = null;
                fighter.Status = previousStatus;
                fighter.ProvisionalRecoveryStatus = null;
            }

            foreach (TacticalCombatSide side in _sides)
                if (reassign[(int)side.Side])
                    AssignSurvivors(side.Side);
        }

        /// <summary>
        /// Assigns an available berth using the encounter's carrier and station order.
        /// </summary>
        /// <param name="fighter">The squadron being assigned a berth.</param>
        /// <param name="provisional">Whether to remember airborne assignments until damage settles.</param>
        private void AssignSurvivor(CombatUnit fighter, bool provisional)
        {
            foreach (CombatUnit carrier in _registeredMobileUnits)
                if (
                    !carrier.IsFighter
                    && carrier.Side == fighter.Side
                    && (
                        carrier.IsActiveDisplayObject
                        || carrier.Status
                            is CombatUnitStatus.EnteringHyperspace
                                or CombatUnitStatus.AwaitingWithdrawal
                                or CombatUnitStatus.Withdrawn
                    )
                    && TryAssignSurvivor(fighter, _carriers[carrier.InstanceID], provisional)
                )
                    return;

            if (
                GetSide(fighter.Side).FactionIndex == 1
                && BattleStation != null
                && (BattleStation.IsOperational || BattleStation.HasDeparted)
            )
                TryAssignSurvivor(fighter, _carriers[BattleStation.Unit.InstanceID], provisional);
        }

        /// <summary>
        /// Commits a survivor's new berth and releases any prior carrier or reservation.
        /// </summary>
        /// <param name="fighter">The surviving squadron.</param>
        /// <param name="carrier">The carrier being considered for the survivor.</param>
        /// <param name="provisional">Whether an airborne fighter may still be reassigned.</param>
        /// <returns>Whether the new carrier admitted the squadron.</returns>
        private bool TryAssignSurvivor(
            CombatUnit fighter,
            TacticalCombatCarrier carrier,
            bool provisional
        )
        {
            string previousCarrierID = fighter.CarrierID;
            CombatUnitStatus previousStatus = fighter.Status;
            bool airborne = fighter.IsTargetable;
            if (!carrier.AttachSurvivor(fighter))
                return false;
            if (provisional && airborne)
                fighter.ProvisionalRecoveryStatus = previousStatus;

            if (_recoveries.Remove(fighter, out var recovery) && recovery.Carrier != carrier)
                recovery.Carrier.Detach(fighter);
            if (
                previousCarrierID != null
                && previousCarrierID != carrier.Unit.InstanceID
                && _carriers.TryGetValue(previousCarrierID, out var previous)
                && previous != recovery?.Carrier
            )
                previous.Detach(fighter);
            return true;
        }

        /// <summary>
        /// Exposes the final result after the end-of-combat presentation delay.
        /// </summary>
        private void Complete()
        {
            if (IsComplete)
                return;
            if (_completionStarted)
            {
                ApplyPendingComponentChanges(fightersOnly: true);
                ReconcileSurvivorBerths();
            }
            IsComplete = true;
            Completed?.Invoke();
        }
    }
}
