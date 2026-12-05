using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Gameplay;
using Rebellion.Multiplayer.Tactical;
using Rebellion.Tactical;
using Rebellion.Tactical.Synchronization;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Tactical
{
    public sealed partial class TacticalCombatSynchronizationTests
    {
        [Test]
        public void ApplySynchronizedEvents_SeparateState_ReplaysOnlyAfterReliableBatch()
        {
            TacticalCombatSession authority = CreateAuthority();
            TacticalCombatSession replica = CreateReplica();
            TacticalCombatSnapshot state = authority.CaptureSnapshot(1);
            state.Effects = Array.Empty<TacticalCombatEvent>();
            List<TacticalCombatShot> shots = new();
            replica.ShotFired += shots.Add;
            TacticalCombatEvent fire = NetworkShot();
            fire.FiringArc = TacticalWeaponArc.Forward;
            fire.HardpointIndex = 0;

            replica.ApplySnapshot(state);

            Assert.IsEmpty(shots);
            replica.ApplySynchronizedEvents(
                MultiplayerTacticalSnapshotCodec.DecodeEffects(
                    MultiplayerTacticalSnapshotCodec.EncodeEffects(new[] { fire })
                )
            );
            WeaponData weapon = replica
                .GetUnit("empire")
                .GetHardpointsFacing(TacticalWeaponArc.Forward)[0]
                .Weapon;
            Assert.AreSame(weapon, shots.Single().MountedWeapon);
            Assert.AreEqual(
                authority.GetUnit("empire").Position,
                replica.GetUnit("empire").Position
            );
            Assert.AreEqual(authority.GetUnit("alliance").Hull, replica.GetUnit("alliance").Hull);
        }

        [Test]
        public void ApplyCapturedProjection_FiringSound_PlaysTheHardpointSoundForTheOtherPlayer()
        {
            FactionThemes definition = TacticalTestData.CreateAudioTheme(
                new SpaceCombatTheme
                {
                    SoundEffects = new()
                    {
                        new()
                        {
                            Name = "bow-laser",
                            Variants = new() { "test/forward-battery" },
                        },
                    },
                }
            );
            TacticalCombatSession authority = CreateSession(
                CombatSide.Attacker,
                new SystemRandomProvider(12),
                definition: definition
            );
            TacticalCombatSession replica = CreateSession(
                CombatSide.Defender,
                new SystemRandomProvider(12),
                definition: definition
            );
            authority.ConfigureSynchronizedAuthority();
            replica.ConfigureSynchronizedReplica();
            CombatUnit source = authority.GetUnit("empire");
            source.GetHardpointsFacing(TacticalWeaponArc.Forward)[0].Weapon.FiringSound =
                "bow-laser";
            List<string> played = new();
            replica.Audio.Playback = (clip, _) =>
            {
                played.Add(clip);
                return null;
            };

            authority.Audio.EnqueueFiringSound(
                new TacticalCombatShot(
                    source,
                    authority.GetUnit("alliance"),
                    HardpointWeaponType.LaserCannon,
                    1,
                    TacticalWeaponArc.Forward
                ),
                1
            );
            ApplyCapturedProjection(replica, authority.CaptureSnapshot(1));
            replica.Audio.Update();

            CollectionAssert.AreEqual(new[] { "test/forward-battery" }, played);
        }

        [Test]
        public void ApplySynchronizedEvents_InvalidLaterParticipant_RejectsEntireBatchBeforePlayback()
        {
            TacticalCombatSession replica = CreateReplica();
            int shots = 0;
            replica.ShotFired += _ => shots++;
            TacticalCombatEvent invalid = NetworkShot();
            invalid.TargetID = "unknown-unit";

            Assert.Throws<ArgumentException>(() =>
                replica.ApplySynchronizedEvents(new[] { NetworkShot(), invalid })
            );

            Assert.Zero(shots);
        }

        [Test]
        public void ApplySynchronizedEvents_InvalidHardpoint_RejectsEntireBatchBeforePlayback()
        {
            TacticalCombatSession replica = CreateReplica();
            int shots = 0;
            replica.ShotFired += _ => shots++;
            TacticalCombatEvent invalid = NetworkShot();
            invalid.FiringArc = TacticalWeaponArc.Forward;
            invalid.HardpointIndex = int.MaxValue;

            Assert.Throws<ArgumentException>(() =>
                replica.ApplySynchronizedEvents(new[] { NetworkShot(), invalid })
            );

            Assert.Zero(shots);
        }

        [Test]
        public void ApplySnapshot_EmbeddedEffects_RejectsWithoutChangingParticipant()
        {
            TacticalCombatSession authority = CreateAuthority();
            TacticalCombatSession replica = CreateReplica();
            TacticalCombatSnapshot state = authority.CaptureSnapshot(1);
            state.Units[0].Position.X += 100;
            state.Effects = new[] { NetworkShot() };
            var position = replica.Units[0].Position;

            Assert.Throws<ArgumentException>(() => replica.ApplySnapshot(state));

            Assert.AreEqual(position, replica.Units[0].Position);
        }

        [Test]
        public void ApplySnapshot_FailedAttack_DefersMovieAndPreservesReliableCueOrdering()
        {
            TacticalCombatSession authority = CreateStationSession(CombatSide.Defender);
            TacticalCombatSession replica = CreateStationSession(CombatSide.Attacker);
            authority.ConfigureSynchronizedAuthority();
            replica.ConfigureSynchronizedReplica();
            authority.SetOrder(
                authority.GetGroup(authority.GetUnit("fighter")),
                TacticalCombatOrder.AttackBattleStation
            );
            for (int frame = 0; frame < 100 && authority.ActiveAttackRun == null; frame++)
                authority.Advance(50);
            List<string> observed = new();
            replica.Audio.NotificationRequested += (message, _) =>
            {
                if (message == 315)
                    observed.Add("cue");
            };
            replica.AttackRunMovieRequested += _ => observed.Add("movie");
            replica.UnitDestroyed += unit =>
            {
                if (unit.InstanceID == "fighter")
                    observed.Add("destroyed");
            };
            authority.ActiveAttackRun.ApplyState(TacticalCombatAttackRunState.Failed);
            TacticalCombatSnapshot state = authority.CaptureSnapshot(1);
            TacticalCombatEvent[] effects = state.Effects;
            state.Effects = Array.Empty<TacticalCombatEvent>();

            replica.ApplySnapshot(state);
            Assert.IsEmpty(observed);
            Assert.IsNotNull(replica.PendingAttackRunMovie);
            replica.ApplySynchronizedEvents(effects);

            CollectionAssert.AreEqual(new[] { "cue", "movie", "destroyed" }, observed);
            replica.ApplySnapshot(authority.CaptureSnapshot(2));
            CollectionAssert.AreEqual(new[] { "cue", "movie", "destroyed" }, observed);
        }

        /// <summary>
        /// Creates a valid presentation edge between the fixture's opposing participants.
        /// </summary>
        /// <returns>The detached effect without a gameplay mutation.</returns>
        private static TacticalCombatEvent NetworkShot() =>
            new()
            {
                Kind = TacticalCombatEventKind.Shot,
                SourceID = "empire",
                TargetID = "alliance",
                Weapon = HardpointWeaponType.LaserCannon,
                Strength = 1,
            };
    }
}
