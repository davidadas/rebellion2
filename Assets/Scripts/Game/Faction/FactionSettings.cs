using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Factions
{
    /// <summary>
    /// Identifies the direction of a popular-support change.
    /// </summary>
    public enum SupportChange
    {
        Increase,
        Decrease,
    }

    /// <summary>
    /// Defines faction-specific gameplay settings.
    /// These settings affect game mechanics for all players controlling this faction,
    /// not just AI behavior.
    /// </summary>
    [PersistableObject]
    public class FactionSettings
    {
        private int _refinementMultiplier = 1;
        private int _resourceProcessingPointsPerFacility;
        private int _garrisonEfficiency = 1;
        private int _troopEffectiveness = 1;
        private int _uprisingResistance = 1;
        private int _fixedCapitalSupportShift;
        private int _fixedCapitalOpposingSupportLimit = 100;
        private HeadquartersSettings _headquarters = new HeadquartersSettings();
        private List<string> _conquestOfficerInstanceIDs = new List<string>();

        /// <summary>
        /// Multiplier applied when converting raw/refined production into material supply.
        /// </summary>
        public int RefinementMultiplier
        {
            get => _refinementMultiplier;
            set => _refinementMultiplier = Math.Max(1, value);
        }

        public int ResourceProcessingPointsPerFacility
        {
            get => _resourceProcessingPointsPerFacility;
            set => _resourceProcessingPointsPerFacility = Math.Max(1, value);
        }

        /// <summary>
        /// Legacy faction value retained for compatibility with saved launch settings.
        /// Sector garrison reduction is authored on ships through SectorSuppression.
        /// </summary>
        public int GarrisonEfficiency
        {
            get => _garrisonEfficiency;
            set => _garrisonEfficiency = Math.Max(1, value);
        }

        /// <summary>
        /// Hostile troop weight multiplier in support calculations.
        /// Higher values mean enemy troops count for more when evaluating support.
        /// </summary>
        public int TroopEffectiveness
        {
            get => _troopEffectiveness;
            set => _troopEffectiveness = Math.Max(1, value);
        }

        /// <summary>
        /// Garrison strength multiplier during uprising incidents in sectors supported by
        /// an operational suppression ship.
        /// </summary>
        public int UprisingResistance
        {
            get => _uprisingResistance;
            set => _uprisingResistance = Math.Max(1, value);
        }

        /// <summary>
        /// Whether support shift calculations are inverted for this faction.
        /// </summary>
        public bool InvertSupportShift { get; set; } = false;

        /// <summary>
        /// Popular-support shift applied on core-sector planets when this faction's
        /// bombardment destroys civilian structures.
        /// </summary>
        public int CivilianBombardmentCoreSupportPenalty { get; set; }

        /// <summary>
        /// Popular-support shift applied on outer-rim planets when this faction's
        /// bombardment destroys civilian structures.
        /// </summary>
        public int CivilianBombardmentOuterRimSupportPenalty { get; set; }

        /// <summary>
        /// Divisor used to convert battle losses into global officer-loyalty changes favoring
        /// this faction.
        /// </summary>
        public int BattleLossLoyaltyDivisor { get; set; }

        /// <summary>
        /// Condition under which the weak support penalty triggers.
        /// </summary>
        public SupportChange SupportResistance { get; set; } = SupportChange.Increase;

        /// <summary>
        /// Points this faction contributes to a sector shift when it gains or loses a fixed capital.
        /// </summary>
        public int FixedCapitalSupportShift
        {
            get => _fixedCapitalSupportShift;
            set => _fixedCapitalSupportShift = Math.Clamp(value, 0, 100);
        }

        /// <summary>
        /// Skip planets at or above this level of opposing support when this faction benefits.
        /// </summary>
        public int FixedCapitalOpposingSupportLimit
        {
            get => _fixedCapitalOpposingSupportLimit;
            set => _fixedCapitalOpposingSupportLimit = Math.Clamp(value, 0, 100);
        }

        public HeadquartersSettings Headquarters
        {
            get => _headquarters ??= new HeadquartersSettings();
            set => _headquarters = value ?? new HeadquartersSettings();
        }

        /// <summary>
        /// Officers whose capture is required when an opponent pursues a conquest victory.
        /// </summary>
        public List<string> ConquestOfficerInstanceIDs
        {
            get => _conquestOfficerInstanceIDs ??= new List<string>();
            set => _conquestOfficerInstanceIDs = value ?? new List<string>();
        }

        /// <summary>
        /// Captures faction rules without sharing mutable headquarters or victory settings.
        /// </summary>
        /// <returns>An independent copy retaining the stored rule values.</returns>
        public FactionSettings CreateCopy()
        {
            return new FactionSettings
            {
                _refinementMultiplier = _refinementMultiplier,
                _resourceProcessingPointsPerFacility = _resourceProcessingPointsPerFacility,
                _garrisonEfficiency = _garrisonEfficiency,
                _troopEffectiveness = _troopEffectiveness,
                _uprisingResistance = _uprisingResistance,
                _headquarters = _headquarters?.CreateCopy(),
                _conquestOfficerInstanceIDs = _conquestOfficerInstanceIDs?.ToList(),
                InvertSupportShift = InvertSupportShift,
                CivilianBombardmentCoreSupportPenalty = CivilianBombardmentCoreSupportPenalty,
                CivilianBombardmentOuterRimSupportPenalty =
                    CivilianBombardmentOuterRimSupportPenalty,
                BattleLossLoyaltyDivisor = BattleLossLoyaltyDivisor,
                SupportResistance = SupportResistance,
                FixedCapitalSupportShift = FixedCapitalSupportShift,
                FixedCapitalOpposingSupportLimit = FixedCapitalOpposingSupportLimit,
            };
        }
    }

    /// <summary>
    /// Defines permanent headquarters behavior for a faction.
    /// </summary>
    [PersistableObject]
    public class HeadquartersSettings
    {
        private int _lossPenalty;

        public string FacilityTypeID { get; set; }
        public bool IsMobile { get; set; }
        public bool IsBombardable { get; set; }

        /// <summary>
        /// Support points lost on each populated planet in the sector when the mobile headquarters is destroyed.
        /// </summary>
        public int LossPenalty
        {
            get => _lossPenalty;
            set => _lossPenalty = Math.Clamp(value, 0, 100);
        }

        /// <summary>
        /// Captures the headquarters rules for one faction.
        /// </summary>
        /// <returns>An independent copy of the rule values.</returns>
        public HeadquartersSettings CreateCopy() =>
            new HeadquartersSettings
            {
                FacilityTypeID = FacilityTypeID,
                IsMobile = IsMobile,
                IsBombardable = IsBombardable,
                LossPenalty = LossPenalty,
            };
    }
}
