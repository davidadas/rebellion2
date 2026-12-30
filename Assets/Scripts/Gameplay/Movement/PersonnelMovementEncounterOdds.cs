using System;
using System.Collections.Generic;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Identifies the part of a planetary system the personnel are crossing.
    /// </summary>
    internal enum PersonnelMovementEncounterLocation
    {
        Surface,
        Orbit,
        SurfaceAndOrbit,
    }

    /// <summary>
    /// Describes every hostile detection attempt facing one personnel movement group.
    /// </summary>
    public sealed class PersonnelMovementEncounterOdds
    {
        /// <summary>
        /// Gets the eligible detector attempts in scene traversal order.
        /// </summary>
        public IReadOnlyList<PersonnelMovementDetectorOdds> Detectors { get; }

        /// <summary>
        /// Creates a personnel movement encounter projection.
        /// </summary>
        /// <param name="detectors">The eligible detector attempts.</param>
        internal PersonnelMovementEncounterOdds(
            IReadOnlyList<PersonnelMovementDetectorOdds> detectors
        )
        {
            Detectors = detectors ?? throw new ArgumentNullException(nameof(detectors));
        }
    }

    /// <summary>
    /// Describes one hostile detector's odds against a personnel movement group.
    /// </summary>
    public sealed class PersonnelMovementDetectorOdds
    {
        private readonly IReadOnlyDictionary<IMissionParticipant, double> _evasionProbabilities;

        /// <summary>
        /// Gets the hostile detector.
        /// </summary>
        public ISceneNode Detector { get; }

        /// <summary>
        /// Gets the eligible officer supporting the detector, when one is assigned.
        /// </summary>
        public Officer Commander { get; }

        /// <summary>
        /// Gets this detector's chance to detect the movement group.
        /// </summary>
        public int DetectionProbability { get; }

        /// <summary>
        /// Creates one detector projection.
        /// </summary>
        /// <param name="detector">The hostile detector.</param>
        /// <param name="commander">The supporting commander, when present.</param>
        /// <param name="detectionProbability">The detection percentage.</param>
        /// <param name="evasionProbabilities">Participant evasion percentages.</param>
        internal PersonnelMovementDetectorOdds(
            ISceneNode detector,
            Officer commander,
            int detectionProbability,
            IReadOnlyDictionary<IMissionParticipant, double> evasionProbabilities
        )
        {
            Detector = detector ?? throw new ArgumentNullException(nameof(detector));
            Commander = commander;
            DetectionProbability = detectionProbability;
            _evasionProbabilities =
                evasionProbabilities
                ?? throw new ArgumentNullException(nameof(evasionProbabilities));
        }

        /// <summary>
        /// Returns one participant's chance to evade this detector.
        /// </summary>
        /// <param name="participant">The participant attempting to evade.</param>
        /// <returns>The configured evasion percentage, or zero when absent.</returns>
        public double GetEvasionProbability(IMissionParticipant participant)
        {
            return
                participant != null
                && _evasionProbabilities.TryGetValue(participant, out double probability)
                ? probability
                : 0;
        }
    }
}
