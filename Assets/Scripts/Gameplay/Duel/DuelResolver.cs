using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves officer encounters and combat-based injuries.
    /// </summary>
    internal sealed class DuelResolver
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _random;
        private readonly ProbabilityTable _captureAvoidance;
        private readonly JediCommands _jediCommands;

        /// <summary>
        /// Creates the authoritative resolver for officer encounter requests.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="random">The deterministic simulation random source.</param>
        /// <param name="jediCommands">The Force progression operations.</param>
        public DuelResolver(
            GameRoot game,
            IRandomNumberProvider random,
            JediCommands jediCommands = null
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _jediCommands = jediCommands ?? new JediCommands(game, random);
            _captureAvoidance = new ProbabilityTable(
                _game.Config.DuelResolution.CombatCaptureAvoidance
            );
        }

        /// <summary>
        /// Rolls an officer's combat-based injury and resolves survival after positive damage.
        /// </summary>
        /// <param name="officer">The officer exposed to injury.</param>
        /// <returns>The resulting injury and death notifications.</returns>
        internal List<GameResult> InjureOfficer(Officer officer)
        {
            GameConfig.DuelResolutionConfig config = _game.Config.DuelResolution;
            int injury = TryRollInjury(
                Math.Max(
                    config.MinimumInjuryChance,
                    config.CaptureEvasionInjuryBaseChance
                        - officer.GetEffectiveRating(SkillRating.Combat)
                )
            );
            List<GameResult> results = new List<GameResult>();
            ApplyDamage(officer, injury, null, null, results);
            return results;
        }

        /// <summary>
        /// Returns whether both participants remain eligible opponents at the same planet.
        /// </summary>
        /// <param name="encountered">The participant facing capture, destruction, or evasion.</param>
        /// <param name="opposing">The opposing participant.</param>
        /// <returns>True when authoritative duel resolution may proceed.</returns>
        internal static bool CanResolveDuel(
            IMissionParticipant encountered,
            IMissionParticipant opposing
        )
        {
            if (encountered == null || opposing == null)
                return false;
            if (encountered == opposing)
                return false;
            if (!IsEligible(encountered) || !IsEligible(opposing))
                return false;
            if (encountered.GetTransitMovement() != null || opposing.GetTransitMovement() != null)
                return false;
            if (encountered.GetOwnerInstanceID() == opposing.GetOwnerInstanceID())
                return false;
            Planet location = encountered.GetParentOfType<Planet>();
            return location != null && opposing.GetParentOfType<Planet>() == location;
        }

        /// <summary>
        /// Returns whether one selected participant can still enter another duel.
        /// </summary>
        /// <param name="participant">The selected participant.</param>
        /// <returns>True when the participant remains active and free.</returns>
        internal static bool IsEligible(IMissionParticipant participant) =>
            participant switch
            {
                Officer officer => !officer.IsKilled && !officer.IsCaptured,
                SpecialForces specialForces => specialForces.GetParent() != null
                    && specialForces.IsActive()
                    && specialForces.ManufacturingStatus == ManufacturingStatus.Complete,
                _ => false,
            };

        /// <summary>
        /// Applies capture, injury, and advancement outcomes for one encounter.
        /// </summary>
        /// <param name="encountered">The participant facing capture, destruction, or evasion.</param>
        /// <param name="opposing">The opposing participant.</param>
        /// <param name="imagePath">The image accompanying the duel report.</param>
        /// <param name="audioPath">The audio accompanying the duel report.</param>
        /// <param name="sourceEventInstanceID">The authored event initiating the encounter, when applicable.</param>
        /// <returns>The ordered capture, injury, and duel results; empty when the opponents are ineligible.</returns>
        public List<GameResult> Resolve(
            IMissionParticipant encountered,
            IMissionParticipant opposing,
            string imagePath = null,
            string audioPath = null,
            string sourceEventInstanceID = null
        )
        {
            List<GameResult> reactions = new List<GameResult>();
            if (!CanResolveDuel(encountered, opposing))
                return reactions;

            Planet location = encountered.GetParentOfType<Planet>();
            int injuryBefore = (encountered as Officer)?.InjuryPoints ?? 0;
            int encounteredCombat = encountered.GetEffectiveRating(SkillRating.Combat);
            int opposingCombat = opposing.GetEffectiveRating(SkillRating.Combat);
            bool captured = TryDefeatEncounteredParticipant(
                encountered,
                opposing,
                location,
                encounteredCombat,
                opposingCombat,
                sourceEventInstanceID,
                reactions,
                out bool evadedCapture
            );
            if (evadedCapture && encountered is Officer encounteredForceUser)
            {
                ForceExperienceResult growth = _jediCommands.ApplyCaptureEvasionGrowth(
                    encounteredForceUser,
                    sourceEventInstanceID
                );
                if (growth != null)
                    reactions.Add(growth);
            }
            int encounteredInjury = (encountered as Officer)?.InjuryPoints - injuryBefore ?? 0;
            encounteredCombat = encountered.GetEffectiveRating(SkillRating.Combat);
            opposingCombat = opposing.GetEffectiveRating(SkillRating.Combat);
            if (encounteredInjury == 0 && (encountered is Officer || IsEligible(encountered)))
            {
                encounteredInjury = TryRollInjury(
                    Math.Max(
                        _game.Config.DuelResolution.MinimumInjuryChance,
                        opposingCombat - encounteredCombat
                    )
                );
                ApplyDamage(
                    encountered,
                    encounteredInjury,
                    opposing,
                    sourceEventInstanceID,
                    reactions
                );
            }
            int opposingInjury = CalculateOpposingParticipantDamage(
                encounteredCombat,
                opposingCombat
            );

            ApplyDamage(opposing, opposingInjury, encountered, sourceEventInstanceID, reactions);
            if (opposingInjury > 0 && encountered is Officer encounteredOfficer)
                encounteredOfficer.IncrementBaseRating(
                    SkillRating.Combat,
                    _game.Config.DuelResolution.CombatReward
                );
            if (encounteredInjury > 0 && opposing is Officer opposingOfficer)
                opposingOfficer.IncrementBaseRating(
                    SkillRating.Combat,
                    _game.Config.DuelResolution.CombatReward
                );

            reactions.Add(
                Stamp(
                    new DuelCompletedResult
                    {
                        EncounteredParticipant = encountered,
                        OpposingParticipant = opposing,
                        Location = location,
                        EncounteredParticipantDefeated = !IsEligible(encountered),
                        OpposingParticipantDefeated = !IsEligible(opposing),
                        EncounteredOfficerCaptured =
                            captured && encountered is Officer { IsKilled: false },
                        EncounteredOfficerInjury = encounteredInjury,
                        OpposingOfficerInjury = opposingInjury,
                        ImagePath = imagePath,
                        AudioPath = audioPath,
                        Tick = _game.CurrentTick,
                    },
                    sourceEventInstanceID
                )
            );
            return reactions;
        }

        /// <summary>
        /// Resolves whether the encountered participant avoids defeat and records capture or
        /// destruction when the opposing participant succeeds.
        /// </summary>
        /// <param name="encountered">The encountered.</param>
        /// <param name="opposing">The opposing.</param>
        /// <param name="location">The location.</param>
        /// <param name="encounteredCombat">The encountered combat.</param>
        /// <param name="opposingCombat">The opposing combat.</param>
        /// <param name="sourceEventInstanceID">The authored event initiating the encounter, when applicable.</param>
        /// <param name="reactions">The reactions.</param>
        /// <param name="evadedCapture">Whether the encountered participant passed the avoidance roll.</param>
        /// <returns>True when the encountered officer is captured; otherwise false.</returns>
        private bool TryDefeatEncounteredParticipant(
            IMissionParticipant encountered,
            IMissionParticipant opposing,
            Planet location,
            int encounteredCombat,
            int opposingCombat,
            string sourceEventInstanceID,
            List<GameResult> reactions,
            out bool evadedCapture
        )
        {
            int baseChance = _captureAvoidance.Lookup(encounteredCombat - opposingCombat);
            double avoidanceChance = encountered is Officer officer
                ? officer.GetCaptureEvasionChance(baseChance)
                : baseChance;
            evadedCapture = _random.RollPercent(avoidanceChance);
            GameConfig.DuelResolutionConfig config = _game.Config.DuelResolution;
            int injury = TryRollInjury(
                Math.Max(
                    config.MinimumInjuryChance,
                    config.CaptureEvasionInjuryBaseChance - encounteredCombat
                )
            );
            ApplyDamage(encountered, injury, opposing, sourceEventInstanceID, reactions);
            if (evadedCapture || !IsEligible(encountered))
                return false;

            if (encountered is SpecialForces specialForces)
            {
                DestroySpecialForces(
                    specialForces,
                    opposing,
                    location,
                    sourceEventInstanceID,
                    reactions
                );
                return false;
            }

            if (encountered is not Officer encounteredOfficer)
                return false;

            if (
                !encounteredOfficer.TryCapture(
                    opposing.GetOwnerInstanceID(),
                    _game.Config?.Captive?.EscapeAttemptInterval,
                    _game.CurrentTick,
                    _random
                )
            )
                return false;

            reactions.Add(
                Stamp(
                    new OfficerCaptureChangedResult
                    {
                        TargetOfficer = encounteredOfficer,
                        IsCaptured = true,
                        CaptorInstanceID = encounteredOfficer.CaptorInstanceID,
                        ParentAtCapture = encountered.GetParent(),
                        MissionInstanceID = (encounteredOfficer.GetParent() as Mission)?.InstanceID,
                        CapturingUnit = opposing,
                        CapturedOfficer = encounteredOfficer,
                        LinkedOfficer = opposing as Officer,
                        Context = location,
                        Tick = _game.CurrentTick,
                    },
                    sourceEventInstanceID
                )
            );
            return true;
        }

        /// <summary>
        /// Resolves damage to the opposing participant from the encountered participant's combat advantage.
        /// </summary>
        /// <param name="encounteredCombat">The encountered combat.</param>
        /// <param name="opposingCombat">The opposing combat.</param>
        /// <returns>The calculated opposing officer injury.</returns>
        private int CalculateOpposingParticipantDamage(int encounteredCombat, int opposingCombat) =>
            TryRollInjury(
                Math.Max(
                    _game.Config.DuelResolution.MinimumInjuryChance,
                    encounteredCombat - opposingCombat
                )
            );

        /// <summary>
        /// Resolves an injury chance and generates its configured severity.
        /// </summary>
        /// <param name="chance">The percentage chance of injury.</param>
        /// <returns>The injury severity, or zero when avoided.</returns>
        private int TryRollInjury(int chance)
        {
            if (!_random.RollPercent(chance))
                return 0;

            GameConfig.DuelResolutionConfig config = _game.Config.DuelResolution;
            return config.InjuryBase
                + _random.NextInt(0, chance + 1)
                + _random.NextInt(0, config.InjurySecondaryRollMaximum + 1);
        }

        /// <summary>
        /// Applies positive damage as officer injury or special-forces destruction.
        /// </summary>
        /// <param name="injured">The participant receiving the damage.</param>
        /// <param name="injury">The resolved injury severity.</param>
        /// <param name="beneficiary">The opposing participant responsible for the damage.</param>
        /// <param name="sourceEventInstanceID">The authored event initiating the encounter, when applicable.</param>
        /// <param name="reactions">The result collection receiving the injury report.</param>
        private void ApplyDamage(
            IMissionParticipant injured,
            int injury,
            IMissionParticipant beneficiary,
            string sourceEventInstanceID,
            List<GameResult> reactions
        )
        {
            if (injury <= 0)
                return;

            if (injured is SpecialForces specialForces)
            {
                DestroySpecialForces(
                    specialForces,
                    beneficiary,
                    specialForces.GetParentOfType<Planet>(),
                    sourceEventInstanceID,
                    reactions
                );
                return;
            }

            if (injured is not Officer injuredOfficer)
                return;

            int previousInjury = injuredOfficer.InjuryPoints;
            injuredOfficer.ApplyInjury(injury, _game.Config.Recovery.MaxInjuryPoints);
            if (injuredOfficer.InjuryPoints > 0)
                PersonnelCommands.RelieveCommand(
                    injuredOfficer,
                    _game.CurrentTick,
                    reactions,
                    sourceEventInstanceID: sourceEventInstanceID
                );
            reactions.Add(
                Stamp(
                    new OfficerInjuryChangedResult
                    {
                        Officer = injuredOfficer,
                        ParentAtInjury = injuredOfficer.GetParent(),
                        PreviousInjuryPoints = previousInjury,
                        MissionInstanceID = (injuredOfficer.GetParent() as Mission)?.InstanceID,
                        Severity = injury,
                        Tick = _game.CurrentTick,
                    },
                    sourceEventInstanceID
                )
            );
            if (
                !injuredOfficer.IsMain
                && _random.RollPercent(_game.Config.Assassination.KillProbability)
            )
            {
                OfficerKilledResult killed = Stamp(
                    new OfficerKilledResult
                    {
                        TargetOfficer = injuredOfficer,
                        ParentAtDeath = injuredOfficer.GetParent(),
                        Assassin = beneficiary as IGameEntity,
                        Context = injuredOfficer.GetParentOfType<Planet>(),
                        Tick = _game.CurrentTick,
                    },
                    sourceEventInstanceID
                );
                new PersonnelCommands(_game, new PersonnelQueries(_game)).KillOfficer(
                    injuredOfficer
                );
                reactions.Add(killed);
            }
        }

        /// <summary>
        /// Removes a defeated special-forces participant and records the combat loss.
        /// </summary>
        /// <param name="specialForces">The defeated participant.</param>
        /// <param name="opponent">The opposing participant responsible for the loss.</param>
        /// <param name="location">The encounter location.</param>
        /// <param name="sourceEventInstanceID">The authored event initiating the encounter.</param>
        /// <param name="reactions">The result collection receiving the destruction result.</param>
        private void DestroySpecialForces(
            SpecialForces specialForces,
            IMissionParticipant opponent,
            Planet location,
            string sourceEventInstanceID,
            List<GameResult> reactions
        )
        {
            if (specialForces?.GetParent() == null)
                return;

            _game.DeleteNode(specialForces);
            reactions.Add(
                Stamp(
                    new UnitDestroyedResult
                    {
                        DestroyedObject = specialForces,
                        DestroyedBy = opponent as IGameEntity,
                        Context = location,
                        Reason = UnitDestructionReason.Combat,
                        Tick = _game.CurrentTick,
                    },
                    sourceEventInstanceID
                )
            );
        }

        /// <summary>
        /// Assigns the originating event ID to a reaction.
        /// </summary>
        /// <typeparam name="T">The emitted result type.</typeparam>
        /// <param name="reaction">The reaction to stamp.</param>
        /// <param name="sourceEventInstanceID">The authored event initiating the encounter, when applicable.</param>
        /// <returns>The stamped reaction.</returns>
        private static T Stamp<T>(T reaction, string sourceEventInstanceID)
            where T : GameResult
        {
            reaction.SourceEventInstanceID = sourceEventInstanceID;
            return reaction;
        }
    }
}
