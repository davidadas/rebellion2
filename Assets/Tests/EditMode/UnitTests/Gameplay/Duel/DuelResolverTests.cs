using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class DuelResolverTests
    {
        [TestCase(99, true)]
        [TestCase(0, false)]
        public void Resolve_CaptureOrEvasion_AppliesInitialInjuryBeforeCapture(
            int avoidanceRoll,
            bool captured
        )
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.IsMain = true;
            opposing.IsMain = true;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { avoidanceRoll, 0, 9, 0, 99 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.AreEqual(captured, encountered.IsCaptured);
            Assert.AreEqual(
                captured,
                results.OfType<DuelCompletedResult>().Single().EncounteredOfficerCaptured
            );
            Assert.AreEqual(10, encountered.InjuryPoints);
            Assert.AreEqual(1, results.OfType<OfficerInjuryChangedResult>().Count());
            Assert.IsInstanceOf<OfficerInjuryChangedResult>(results[0]);
            Assert.AreEqual(
                10,
                results.OfType<DuelCompletedResult>().Single().EncounteredOfficerInjury
            );
            Assert.AreEqual(51, opposing.GetBaseRating(SkillRating.Combat));
        }

        [Test]
        public void Resolve_Capture_ArmsEscapeTimerBeforeRemainingInjuryRolls()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            game.CurrentTick = 100;
            encountered.IsMain = true;
            opposing.IsMain = true;
            game.Config.Captive.EscapeAttemptInterval.Minimum = 48;
            game.Config.Captive.EscapeAttemptInterval.Maximum = 108;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 99, 99, 60, 99, 99 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsTrue(encountered.IsCaptured);
            Assert.AreEqual(160, encountered.NextEscapeAttemptTick);
            Assert.IsEmpty(results.OfType<OfficerInjuryChangedResult>());
        }

        [Test]
        public void Resolve_CapturedOfficerWithoutInitialInjury_AppliesFallbackInjury()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            game.CurrentTick = 100;
            encountered.IsMain = true;
            opposing.IsMain = true;
            game.Config.Captive.EscapeAttemptInterval.Minimum = 48;
            game.Config.Captive.EscapeAttemptInterval.Maximum = 108;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 99, 99, 60, 0, 0, 9, 99 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsTrue(encountered.IsCaptured);
            Assert.AreEqual(10, encountered.InjuryPoints);
            Assert.AreEqual(
                10,
                results.OfType<DuelCompletedResult>().Single().EncounteredOfficerInjury
            );
            Assert.AreEqual(1, results.OfType<OfficerInjuryChangedResult>().Count());
            Assert.AreEqual(51, opposing.GetBaseRating(SkillRating.Combat));
        }

        [Test]
        public void Resolve_EligibleOfficerEvadesCapture_AppliesForceGrowthAfterInitialInjury()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.IsMain = true;
            opposing.IsMain = true;
            encountered.GrowsForceOnMission = true;
            encountered.IsForceEligible = true;
            encountered.ForceValue = 10;
            game.CurrentTick = 42;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 0, 0, 9, 0, 99 })
            );

            List<GameResult> results = commands.Resolve(
                encountered,
                opposing,
                sourceEventInstanceID: "encounter"
            );

            CollectionAssert.AreEqual(
                new[]
                {
                    typeof(OfficerInjuryChangedResult),
                    typeof(ForceExperienceResult),
                    typeof(DuelCompletedResult),
                },
                results.Select(result => result.GetType())
            );
            ForceExperienceResult growth = results.OfType<ForceExperienceResult>().Single();
            Assert.AreEqual(10, growth.PreviousForceRank);
            Assert.AreEqual(11, growth.CurrentForceRank);
            Assert.AreEqual(11, encountered.ForceValue);
            Assert.AreEqual(42, growth.Tick);
            Assert.AreEqual("encounter", growth.SourceEventInstanceID);
        }

        [TestCase(false, 0)]
        [TestCase(true, 11)]
        public void Resolve_OfficerEvadesCapture_RequiresDiscoveredForceAbility(
            bool forceEligible,
            int expectedForce
        )
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.IsMain = true;
            opposing.IsMain = true;
            encountered.GrowsForceOnMission = true;
            encountered.IsForceSensitive = true;
            encountered.IsForceEligible = forceEligible;
            encountered.ForceValue = forceEligible ? 10 : 0;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 0, 0, 9, 0, 99 })
            );

            commands.Resolve(encountered, opposing);

            Assert.AreEqual(expectedForce, encountered.ForceValue);
        }

        [Test]
        public void Resolve_LethalInitialInjury_DoesNotCaptureDeadOfficer()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            game.Config.Assassination.KillProbability = 100;
            encountered.IsMain = false;
            opposing.IsMain = true;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 99, 0, 0, 0, 0, 99 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsTrue(encountered.IsKilled);
            Assert.IsFalse(encountered.IsCaptured);
            Assert.IsEmpty(results.OfType<OfficerCaptureChangedResult>());
            Assert.AreSame(
                encountered,
                results.OfType<OfficerKilledResult>().Single().TargetOfficer
            );
            Assert.AreSame(
                encountered.GetParent(),
                results.OfType<OfficerKilledResult>().Single().ParentAtDeath
            );
            Assert.IsFalse(
                results.OfType<DuelCompletedResult>().Single().EncounteredOfficerCaptured
            );
        }

        [Test]
        public void Resolve_MainOfficerInjured_SurvivesGuaranteedMinorDeathChance()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            game.Config.Assassination.KillProbability = 100;
            encountered.IsMain = true;
            opposing.IsMain = true;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 99, 0, 0, 0, 99 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsFalse(encountered.IsKilled);
            Assert.IsTrue(encountered.IsCaptured);
            Assert.AreEqual(1, encountered.InjuryPoints);
            Assert.IsEmpty(results.OfType<OfficerKilledResult>());
        }

        [Test]
        public void Resolve_InitialInjuryAvoided_UsesFallbackInjury()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.IsMain = true;
            opposing.IsMain = true;
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 0, 99, 0, 0, 0, 99 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.AreEqual(1, encountered.InjuryPoints);
            Assert.AreEqual(1, results.OfType<OfficerInjuryChangedResult>().Count());
        }

        [Test]
        public void Resolve_InitialInjuryLowersCombat_UsesUpdatedRatingForOpposingInjury()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.IsMain = true;
            opposing.IsMain = true;
            encountered.SetBaseRating(SkillRating.Combat, 80);
            opposing.SetBaseRating(SkillRating.Combat, 60);
            DuelResolver commands = new DuelResolver(
                game,
                new SequenceRNG(intValues: new[] { 0, 0, 20, 0, 15 })
            );

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.AreEqual(21, encountered.InjuryPoints);
            Assert.AreEqual(0, opposing.InjuryPoints);
            Assert.AreEqual(
                0,
                results.OfType<DuelCompletedResult>().Single().OpposingOfficerInjury
            );
        }

        [Test]
        public void Resolve_CapturedOfficer_ReturnsNoResultsWithoutRolling()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.IsCaptured = true;
            DuelResolver system = new DuelResolver(game, new ThrowingRNG());

            Assert.IsEmpty(system.Resolve(encountered, opposing));
        }

        [Test]
        public void Resolve_RepeatedPairAfterCapture_ResolvesOnlyFirstDuel()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            DuelResolver system = new DuelResolver(
                game,
                new FixedRandomProvider(new[] { 0.99, 0.99, 0.99 })
            );

            List<GameResult> results = system.Resolve(
                encountered,
                opposing,
                sourceEventInstanceID: "first"
            );
            results.AddRange(
                system.Resolve(encountered, opposing, sourceEventInstanceID: "second")
            );

            Assert.AreEqual(1, results.OfType<DuelCompletedResult>().Count());
            Assert.IsTrue(results.All(result => result.SourceEventInstanceID == "first"));
        }

        [Test]
        public void Resolve_Capture_EmitsOrderedResultsAtCurrentTick()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            game.CurrentTick = 42;
            DuelResolver system = new DuelResolver(
                game,
                new FixedRandomProvider(new[] { 0.99, 0.99, 0.99 })
            );

            List<GameResult> results = system.Resolve(
                encountered,
                opposing,
                "image",
                "audio",
                "event"
            );

            CollectionAssert.AreEqual(
                new[] { typeof(OfficerCaptureChangedResult), typeof(DuelCompletedResult) },
                results.Select(result => result.GetType())
            );
            Assert.IsTrue(
                results.All(result => result.Tick == 42 && result.SourceEventInstanceID == "event")
            );
            DuelCompletedResult outcome = (DuelCompletedResult)results[1];
            Assert.AreEqual("image", outcome.ImagePath);
            Assert.AreEqual("audio", outcome.AudioPath);
        }

        [Test]
        public void Resolve_FailedAvoidance_CapturesEncounteredOfficer()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            DuelResolver system = new DuelResolver(
                game,
                new FixedRandomProvider(new[] { 0.99, 0.99, 0.99 })
            );

            List<GameResult> results = system.Resolve(
                encountered,
                opposing,
                sourceEventInstanceID: "event"
            );

            Assert.IsTrue(encountered.IsCaptured);
            Assert.AreEqual("empire", encountered.CaptorInstanceID);
            Assert.IsTrue(encountered.CanEscape);
            OfficerCaptureChangedResult capture = results
                .OfType<OfficerCaptureChangedResult>()
                .Single();
            Assert.AreSame(encountered, capture.TargetOfficer);
            Assert.AreSame(opposing, capture.CapturingUnit);
            Assert.AreSame(opposing, capture.LinkedOfficer);
            Assert.AreEqual("event", capture.SourceEventInstanceID);
            Assert.IsTrue(
                results.OfType<DuelCompletedResult>().Single().EncounteredOfficerCaptured
            );
        }

        [TestCase(0.5025, false)]
        [TestCase(0.5075, true)]
        public void Resolve_FractionalCaptureEvasionChance_UsesTheFullChance(
            double roll,
            bool captured
        )
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            OfficerTraitDefinition trait = new()
            {
                ID = "evasion",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.CaptureEvasionChance, Percent = 1 },
                },
            };
            encountered.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            encountered.Traits.Add(trait.ID);
            DuelResolver resolver = new(
                game,
                new SequenceRNG(intValues: new[] { 99, 99, 99, 99 }, doubleValues: new[] { roll })
            );

            resolver.Resolve(encountered, opposing);

            Assert.AreEqual(captured, encountered.IsCaptured);
        }

        [Test]
        public void Resolve_Injuries_RewardTheOtherOfficersCombat()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            DuelResolver system = new DuelResolver(
                game,
                new FixedRandomProvider(new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 })
            );

            List<GameResult> results = system.Resolve(encountered, opposing);

            Assert.IsFalse(encountered.IsCaptured);
            Assert.AreEqual(1, encountered.InjuryPoints);
            Assert.AreEqual(1, opposing.InjuryPoints);
            Assert.AreEqual(51, encountered.GetBaseRating(SkillRating.Combat));
            Assert.AreEqual(51, opposing.GetBaseRating(SkillRating.Combat));
            Assert.AreEqual(2, results.OfType<OfficerInjuryChangedResult>().Count());
        }

        [Test]
        public void Resolve_SpecialForcesFailsAvoidance_DestroysEncounteredUnit()
        {
            (GameRoot game, _, Officer opposing) = BuildEncounter();
            Planet planet = opposing.GetParentOfType<Planet>();
            SpecialForces encountered = new SpecialForces
            {
                InstanceID = "commandos",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            encountered.SetBaseRating(SkillRating.Combat, 50);
            game.AttachNode(encountered, planet);
            DuelResolver system = new DuelResolver(game, new FixedRandomProvider(new[] { 0.99 }));

            List<GameResult> results = system.Resolve(encountered, opposing);

            UnitDestroyedResult destroyed = results.OfType<UnitDestroyedResult>().Single();
            DuelCompletedResult duel = results.OfType<DuelCompletedResult>().Single();
            Assert.IsNull(encountered.GetParent());
            Assert.AreSame(encountered, destroyed.DestroyedObject);
            Assert.AreSame(opposing, destroyed.DestroyedBy);
            Assert.AreEqual(UnitDestructionReason.Combat, destroyed.Reason);
            Assert.AreSame(encountered, duel.EncounteredParticipant);
            Assert.IsTrue(duel.EncounteredParticipantDefeated);
            Assert.IsFalse(duel.OpposingParticipantDefeated);
        }

        [Test]
        public void Resolve_SpecialForcesTakesDamage_DestroysOpposingUnit()
        {
            (GameRoot game, Officer encountered, _) = BuildEncounter();
            Planet planet = encountered.GetParentOfType<Planet>();
            encountered.SetBaseRating(SkillRating.Combat, 100);
            SpecialForces opposing = new SpecialForces
            {
                InstanceID = "dark-troopers",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            opposing.SetBaseRating(SkillRating.Combat, 0);
            Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(opposing, ship);
            DuelResolver system = new DuelResolver(
                game,
                new FixedRandomProvider(new[] { 0.0, 0.99, 0.99, 0.0 })
            );

            List<GameResult> results = system.Resolve(encountered, opposing);

            UnitDestroyedResult destroyed = results.OfType<UnitDestroyedResult>().Single();
            DuelCompletedResult duel = results.OfType<DuelCompletedResult>().Single();
            Assert.IsNull(opposing.GetParent());
            Assert.AreSame(opposing, destroyed.DestroyedObject);
            Assert.AreSame(encountered, destroyed.DestroyedBy);
            Assert.AreEqual(UnitDestructionReason.Combat, destroyed.Reason);
            Assert.AreSame(opposing, duel.OpposingParticipant);
            Assert.IsFalse(duel.EncounteredParticipantDefeated);
            Assert.IsTrue(duel.OpposingParticipantDefeated);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Resolve_UnfinishedSpecialForcesParticipant_ReturnsNoResultsWithoutRolling(
            bool unfinishedEncountered
        )
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            Planet planet = encountered.GetParentOfType<Planet>();
            SpecialForces unfinished = new SpecialForces
            {
                InstanceID = "unfinished-special-forces",
                OwnerInstanceID = unfinishedEncountered ? "rebels" : "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            if (unfinishedEncountered)
            {
                game.AttachNode(unfinished, planet);
            }
            else
            {
                Fleet fleet = new Fleet { InstanceID = "fleet", OwnerInstanceID = "empire" };
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = "ship",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(fleet, planet);
                game.AttachNode(ship, fleet);
                game.AttachNode(unfinished, ship);
            }
            DuelResolver system = new DuelResolver(game, new ThrowingRNG());

            List<GameResult> results = system.Resolve(
                unfinishedEncountered ? unfinished : encountered,
                unfinishedEncountered ? opposing : unfinished
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, unfinished.GetParentOfType<Planet>());
        }

        [Test]
        public void Resolve_OfficersOnDifferentPlanets_RejectsDuel()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            Planet other = new Planet
            {
                InstanceID = "other",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            game.AttachNode(other, game.Galaxy.GetChildren<PlanetSector>()[0]);
            game.MoveNode(opposing, other);
            DuelResolver system = new DuelResolver(game, new FixedRandomProvider(new[] { 0.0 }));

            List<GameResult> results = system.Resolve(encountered, opposing);

            Assert.IsEmpty(results);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Resolve_MissingOfficer_ReturnsNoResultsWithoutRolling(bool missingEncountered)
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            DuelResolver commands = new DuelResolver(game, new ThrowingRNG());

            List<GameResult> results = commands.Resolve(
                missingEncountered ? null : encountered,
                missingEncountered ? opposing : null
            );

            Assert.IsEmpty(results);
        }

        [Test]
        public void Resolve_OpposingOfficerInTransit_ReturnsNoResults()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            opposing.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            DuelResolver commands = new DuelResolver(game, new FixedRandomProvider(new[] { 0.99 }));

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsEmpty(results);
            Assert.IsFalse(encountered.IsCaptured);
            Assert.AreEqual(0, encountered.InjuryPoints);
            Assert.AreEqual(0, opposing.InjuryPoints);
        }

        [Test]
        public void Resolve_EncounteredOfficerInTransit_ReturnsNoResults()
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            encountered.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            DuelResolver commands = new DuelResolver(game, new FixedRandomProvider(new[] { 0.99 }));

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsEmpty(results);
            Assert.IsFalse(encountered.IsCaptured);
            Assert.AreEqual(0, encountered.InjuryPoints);
            Assert.AreEqual(0, opposing.InjuryPoints);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void Resolve_OfficerCarriedInTransit_ReturnsNoResults(
            bool opposingTravels,
            bool fleetTransit
        )
        {
            (GameRoot game, Officer encountered, Officer opposing) = BuildEncounter();
            Officer passenger = opposingTravels ? opposing : encountered;
            Planet planet = passenger.GetParentOfType<Planet>();
            Fleet fleet = new()
            {
                InstanceID = "fleet",
                OwnerInstanceID = passenger.OwnerInstanceID,
            };
            game.AttachNode(fleet, planet);
            CapitalShip ship = new()
            {
                InstanceID = "ship",
                OwnerInstanceID = passenger.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            game.MoveNode(passenger, ship);
            IMovable carrier = fleetTransit ? fleet : ship;
            carrier.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            DuelResolver commands = new(game, new ThrowingRNG());

            List<GameResult> results = commands.Resolve(encountered, opposing);

            Assert.IsEmpty(results);
        }

        /// <summary>
        /// Builds encounter.
        /// </summary>
        /// <returns>The constructed encounter.</returns>
        private static (GameRoot game, Officer encountered, Officer opposing) BuildEncounter()
        {
            GameConfig config = new GameConfig();
            config.DuelResolution = new GameConfig.DuelResolutionConfig
            {
                CombatCaptureAvoidance = new Dictionary<int, int> { { 0, 50 } },
                CaptureEvasionInjuryBaseChance = 100,
                MinimumInjuryChance = 1,
                InjuryBase = 1,
                InjurySecondaryRollMaximum = 29,
                CombatReward = 1,
            };
            config.Jedi.ForceGrowthPerMission = 1;
            config.Recovery.MaxInjuryPoints = 100;
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector" };
            game.AttachNode(planetSector, game.Galaxy);
            Planet planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
            };
            game.AttachNode(planet, planetSector);
            Officer encountered = EntityFactory.CreateOfficer("luke", "rebels");
            Officer opposing = EntityFactory.CreateOfficer("vader", "empire");
            encountered.SetBaseRating(SkillRating.Combat, 50);
            opposing.SetBaseRating(SkillRating.Combat, 50);
            game.AttachNode(encountered, planet);
            opposing.IsCaptured = true;
            game.AttachNode(opposing, planet);
            opposing.IsCaptured = false;
            return (game, encountered, opposing);
        }
    }
}
