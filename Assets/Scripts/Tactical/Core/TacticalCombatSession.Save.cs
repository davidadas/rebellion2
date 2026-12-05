using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Random;
using CommandKind = Rebellion.Game.Combat.ActiveBattle.CommandKind;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        internal bool CanCaptureForSave =>
            _battle != null
            && _random is LinearCongruentialRandomProvider
            && !IsSynchronized
            && !IsArriving
            && !IsComplete
            && PendingAttackRunMovie == null;

        /// <summary>
        /// Captures work still pending at the save boundary using the existing saved combatants.
        /// </summary>
        internal void CaptureForSave()
        {
            if (!CanCaptureForSave)
                throw new InvalidOperationException("The encounter cannot be saved at this point.");

            Selection.ProcessPendingCommands();
            if (!CanCaptureForSave)
                throw new InvalidOperationException(
                    "The battle ended before the save was captured."
                );

            _scheduler?.CaptureTime();
            ActiveBattle.ResumeState state = new()
            {
                RandomState = ((LinearCongruentialRandomProvider)_random).State,
                WeaponTimeMilliseconds = _weaponTimeMilliseconds,
                PlayerSide = PlayerSide,
                BattleDepth = BattleDepth,
                ScenerySeed = (SceneryRandom as TacticalCombatSceneryRandom)?.InitialSeed,
                StationCharge = BattleStation?.Charge ?? 0,
                StationDeparted = BattleStation?.HasDeparted == true,
                DirectCommandsSuspended = _directCommandsSuspended,
                Winner = Winner,
                EndingMillisecondsRemaining = _ending.CaptureRemainingMilliseconds(),
                Briefing = _briefing.CaptureState(),
                Selection = Selection.CaptureState(),
                Notifications = Audio.Notifications.CaptureState(),
                LatestAttackGroupID = ActiveAttackRun?.Group.ID,
                InitiallyDockedFighterIDs = _initiallyDockedFighters.ConvertAll(unit =>
                    unit.InstanceID
                ),
                DepartedUnitIDs = _departed.Select(unit => unit.InstanceID).ToList(),
                PendingManeuverGroupIDs = _pendingManeuvers.Select(group => group.ID).ToList(),
                PendingAttackGroupIDs = _pendingAttackOrders.Select(group => group.ID).ToList(),
                AttackerCenter = _centers[0],
                DefenderCenter = _centers[1],
            };

            foreach (var pair in _personnelHostCounts)
                for (int index = 0; index < pair.Value; index++)
                    state.PersonnelHostIDs.Add(pair.Key);

            for (int index = 0; index < _sides.Length; index++)
            {
                ActiveBattle.SideState side = _sides[index].CaptureState();
                side.NextGroupID = _nextGroupID[index];
                side.Outcome = _outcomes[index];
                for (int category = 0; category < _objectGroups.GetLength(1); category++)
                    side.ObjectCategoryGroupIDs.Add(_objectGroups[index, category]?.ID ?? 0);
                for (int category = 0; category < _fighterGroups.GetLength(1); category++)
                    side.FighterCategoryGroupIDs.Add(_fighterGroups[index, category]?.ID ?? 0);
                state.Sides.Add(side);
            }

            HashSet<TacticalCombatGroup> deployed = new(_groups);
            foreach (TacticalCombatGroup group in _groupsByID.Values)
            {
                ActiveBattle.GroupState savedGroup = group.CaptureState(deployed.Contains(group));
                savedGroup.AttackRun = group.AttackRun?.CaptureState();
                state.Groups.Add(savedGroup);
            }

            Dictionary<TacticalCombatCarrier, ActiveBattle.CarrierState> carrierStates = new();
            foreach (TacticalCombatCarrier carrier in _carriers.Values)
            {
                ActiveBattle.CarrierState savedCarrier = carrier.CaptureState();
                carrierStates.Add(carrier, savedCarrier);
                state.Carriers.Add(savedCarrier);
            }
            foreach (var pair in _recoveries)
            {
                ActiveBattle.CarrierState savedCarrier = carrierStates[pair.Value.Carrier];
                if (
                    !savedCarrier.Recoveries.Any(recovery =>
                        recovery.FighterID == pair.Key.InstanceID
                    )
                )
                    savedCarrier.Recoveries.Add(
                        new() { FighterID = pair.Key.InstanceID, Phase = pair.Value.Phase }
                    );
            }

            foreach (var bucket in _commands)
            foreach (Command command in bucket.Value)
                if (CaptureCommand(bucket.Key, command) is { } savedCommand)
                    state.Commands.Add(savedCommand);

            foreach (var bucket in _weaponCommands)
            foreach (Command command in bucket.Value)
                if (CaptureCommand(0, command) is { } savedCommand)
                {
                    savedCommand.DueMilliseconds = bucket.Key;
                    state.Commands.Add(savedCommand);
                }

            _battle.Resume = state;
        }

        /// <summary>
        /// Records one command and the identities of its live participants.
        /// </summary>
        /// <param name="iteration">The original dispatch time.</param>
        /// <param name="command">The queued mutation.</param>
        /// <returns>The saved mutation, or null if dispatch would discard an obsolete group reference.</returns>
        private ActiveBattle.CommandState CaptureCommand(int iteration, Command command)
        {
            TacticalCombatGroup group = command.Group ?? command.Run?.Group;
            if (
                group != null
                && (
                    !ReferenceEquals(_groupsByID.GetValueOrDefault(group.ID), group)
                    || command.Run != null && !ReferenceEquals(group.AttackRun, command.Run)
                )
            )
                return null;

            TacticalCombatShot shot = command.Shot;
            return new()
            {
                Kind = command.Kind,
                Iteration = iteration,
                SourceID = command.Source?.InstanceID,
                TargetID = command.Target?.InstanceID,
                GroupID = group?.ID,
                Append = command.Append,
                Value = command.Value,
                Position = command.Position,
                Weapon = shot.Weapon,
                FiringArc = shot.Arc,
                ComponentID = shot.Mount?.ComponentID,
                BatteryComponentIDs = shot.BatteryMountIndices is { } indices
                    ? Array.ConvertAll(indices, index => shot.BatteryHardpoints[index].ComponentID)
                    : null,
                Strength = shot.Strength,
                System = command.Change.System,
                IsRepair = command.Change.IsRepair,
                AttackDelay = command.Change.AttackDelay,
                MovementDelay = command.Change.MovementDelay,
                DischargedArcMask = command.Change.DischargedArcMask,
                AttackRunState = command.Run == null ? null : command.RunState,
            };
        }

        /// <summary>
        /// Restores references and queued work after the detached unit roster is registered.
        /// </summary>
        /// <param name="state">The saved encounter state.</param>
        private void RestoreSavedState(ActiveBattle.ResumeState state)
        {
            BattleStation?.ApplySnapshot(state.StationCharge, state.StationDeparted);
            _briefing.RestoreState(state.Briefing);
            _centers[0] = state.AttackerCenter;
            _centers[1] = state.DefenderCenter;
            _directCommandsSuspended = state.DirectCommandsSuspended;
            Winner = state.Winner;
            _initiallyDockedFighters.AddRange(state.InitiallyDockedFighterIDs.Select(GetUnit));
            _departed.UnionWith(state.DepartedUnitIDs.Select(GetUnit));
            if (state.EndingMillisecondsRemaining is { } endingMilliseconds)
            {
                _ending.RestoreRemainingMilliseconds(endingMilliseconds);
                _completionStarted = true;
            }

            foreach (ActiveBattle.GroupState savedGroup in state.Groups)
            {
                TacticalCombatGroup restored = TacticalCombatGroup.RestoreState(savedGroup, this);
                RegisterGroup(restored);
                if (savedGroup.Deployed)
                    _groups.Add(restored);
                if (savedGroup.AttackRun != null)
                    CreateAttackRun(restored).RestoreState(savedGroup.AttackRun, GetUnit);
            }
            _groups.Sort((first, second) => first.ID.CompareTo(second.ID));
            if (state.LatestAttackGroupID is int attackGroupID)
                ActiveAttackRun = _groupsByID.GetValueOrDefault(attackGroupID)?.AttackRun;

            foreach (ActiveBattle.SideState side in state.Sides)
            {
                int index = (int)side.Side;
                _nextGroupID[index] = side.NextGroupID;
                _outcomes[index] = side.Outcome;
                for (int category = 0; category < side.ObjectCategoryGroupIDs.Count; category++)
                    _objectGroups[index, category] = _groupsByID.GetValueOrDefault(
                        side.ObjectCategoryGroupIDs[category]
                    );
                for (int category = 0; category < side.FighterCategoryGroupIDs.Count; category++)
                    _fighterGroups[index, category] = _groupsByID.GetValueOrDefault(
                        side.FighterCategoryGroupIDs[category]
                    );
            }

            _pendingManeuvers.UnionWith(
                state.PendingManeuverGroupIDs.Select(id => _groupsByID[id])
            );
            _pendingAttackOrders.UnionWith(
                state.PendingAttackGroupIDs.Select(id => _groupsByID[id])
            );

            foreach (ActiveBattle.CarrierState carrier in state.Carriers)
                _carriers[carrier.UnitID].RestoreState(carrier, GetUnit, _recoveries);
            foreach (CombatUnit unit in _units)
                if (GetUnit(unit.TractorTargetID) is { } target)
                {
                    if (
                        !_tractorSources.TryGetValue(
                            target,
                            out SortedDictionary<uint, CombatUnit> sources
                        )
                    )
                    {
                        sources = new();
                        _tractorSources.Add(target, sources);
                    }
                    sources.Add(unchecked((uint)unit.Index), unit);
                }

            _weaponTimeMilliseconds =
                _clockState.Progress >= ActiveBattle.ClockState.InitialSystemTime
                    ? state.WeaponTimeMilliseconds
                    : null;
            foreach (ActiveBattle.CommandState command in state.Commands)
                RestoreCommand(command);

            Audio.Notifications.RestoreState(state.Notifications);
            Selection.RestoreState(state.Selection, id => _groupsByID.GetValueOrDefault(id));
            _userPaused = true;
            _resumePaused = true;
        }

        /// <summary>
        /// Rebinds a pending command and preserves the ordering of its original interval.
        /// </summary>
        /// <param name="state">The saved mutation.</param>
        private void RestoreCommand(ActiveBattle.CommandState state)
        {
            CommandKind kind = state.Kind;
            CombatUnit source = GetUnit(state.SourceID);
            CombatUnit target = GetUnit(state.TargetID);
            TacticalCombatGroup group = state.GroupID is int groupID ? _groupsByID[groupID] : null;
            TacticalCombatShot shot = kind
                is CommandKind.Fire
                    or CommandKind.FireWeapon
                    or CommandKind.Hit
                ? RestoreShot(state, source, target)
                : default;
            TacticalSystemEvent change =
                state.AttackDelay is float attackDelay && state.MovementDelay is float movementDelay
                    ? new(attackDelay, movementDelay, state.DischargedArcMask)
                    : new(state.System, state.IsRepair);
            TacticalCombatAttackRunState runState = state.AttackRunState ?? default;
            Command command = new(
                kind,
                source,
                target,
                shot,
                change,
                group,
                state.Append,
                kind == CommandKind.AttackRun ? group.AttackRun : null,
                runState,
                state.Value,
                state.Position
            );
            if (state.DueMilliseconds is double dueMilliseconds)
                QueueWeaponCommand(dueMilliseconds, command);
            else
                QueueCommandAt(state.Iteration, command);
            if (kind is CommandKind.TractorLock or CommandKind.TractorUnlock)
                source.TractorCommandPending = true;
        }

        /// <summary>
        /// Resolves saved hardpoint identities to the current battery positions of the firing ship.
        /// </summary>
        /// <param name="state">The saved firing or impact command.</param>
        /// <param name="source">The detached ship that fired.</param>
        /// <param name="target">The unit receiving the discharge.</param>
        /// <returns>The queued shot using the restored battery's positions.</returns>
        private static TacticalCombatShot RestoreShot(
            ActiveBattle.CommandState state,
            CombatUnit source,
            CombatUnit target
        )
        {
            int? hardpointIndex =
                state.ComponentID == null ? null : ResolveIndex(state.ComponentID);
            if (state.Kind == CommandKind.FireWeapon && hardpointIndex == null)
                throw new InvalidDataException(
                    $"Queued weapon fire on '{state.SourceID}' has no hardpoint ID."
                );

            int[] batteryIndices = null;
            if (state.BatteryComponentIDs != null)
            {
                batteryIndices = Array.ConvertAll(state.BatteryComponentIDs, ResolveIndex);
                // Participation is indexed by current battery order during firing and impact handling.
                Array.Sort(batteryIndices);
            }

            return new(
                source,
                target,
                state.Weapon,
                state.Strength,
                state.FiringArc,
                hardpointIndex,
                batteryIndices
            );

            int ResolveIndex(string componentID)
            {
                if (source == null)
                    throw new InvalidDataException(
                        $"Queued shot has no firing unit '{state.SourceID}'."
                    );

                (TacticalWeaponArc arc, int index) = source.GetHardpointLocation(componentID);
                if (arc != state.FiringArc)
                    throw new InvalidDataException(
                        $"Queued shot refers to hardpoint '{componentID}' outside its saved battery on '{state.SourceID}'."
                    );
                return index;
            }
        }
    }
}
