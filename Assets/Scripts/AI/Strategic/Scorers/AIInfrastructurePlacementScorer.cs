using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.AI.Scorers
{
    /// <summary>
    /// Selects production-facility destinations from strategic and local infrastructure value.
    /// </summary>
    public sealed class AIInfrastructurePlacementScorer
    {
        private static readonly BuildingType[] _productionFacilityTypes =
        {
            BuildingType.ConstructionFacility,
            BuildingType.Shipyard,
            BuildingType.TrainingFacility,
        };

        private readonly AITurnContext _context;
        private readonly Dictionary<string, int> _ownedPlanetCountsBySystem = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, int> _knownPlanetCountsBySystem = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, int> _facilityCountsBySystem = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, int> _unminedResourceCountsByPlanet = new(
            StringComparer.Ordinal
        );

        /// <summary>
        /// Creates a placement scorer and its turn-scoped system index.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        public AIInfrastructurePlacementScorer(AITurnContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            foreach (Planet planet in context.Assessment.FactionViewPlanets)
                Increment(_knownPlanetCountsBySystem, context.Assessment.GetPlanetSystemId(planet));

            foreach (Planet planet in context.Assessment.OwnedPlanets)
            {
                string systemId = context.Assessment.GetPlanetSystemId(planet);
                Increment(_ownedPlanetCountsBySystem, systemId);
                IndexInfrastructure(planet, systemId);
            }
        }

        /// <summary>
        /// Returns the strongest destination for a production facility.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted the expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="availableEnergy">Returns energy available after defensive reserves.</param>
        /// <returns>The preferred destination, or null when no candidate is available.</returns>
        public Planet SelectDestination(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            Func<Planet, int> availableEnergy
        )
        {
            return RankDestinations(candidates, demandPlanet, manufacturingType, availableEnergy)
                .FirstOrDefault();
        }

        /// <summary>
        /// Returns production-facility destinations in descending strategic-value order.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted the expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="availableEnergy">Returns energy available after defensive reserves.</param>
        /// <returns>The ranked destinations.</returns>
        public IReadOnlyList<Planet> RankDestinations(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            Func<Planet, int> availableEnergy
        ) =>
            RankDestinations(
                candidates,
                demandPlanet,
                manufacturingType,
                BuildingType.None,
                availableEnergy
            );

        /// <summary>
        /// Returns production-facility destinations in descending strategic-value order.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted the expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="availableEnergy">Returns energy available after defensive reserves.</param>
        /// <returns>The ranked destinations.</returns>
        public IReadOnlyList<Planet> RankDestinations(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            Func<Planet, int> availableEnergy
        )
        {
            return ScoreDestinations(
                    candidates,
                    demandPlanet,
                    manufacturingType,
                    buildingType,
                    availableEnergy
                )
                .Select(candidate => candidate.Planet)
                .ToList();
        }

        /// <summary>
        /// Returns production-facility destinations and their normalized strategic utility.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="availableEnergy">Returns currently available planetary energy.</param>
        /// <returns>Destination scores ordered from strongest to weakest.</returns>
        public IReadOnlyList<(Planet Planet, double Score)> ScoreDestinations(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            Func<Planet, int> availableEnergy
        )
        {
            return EvaluateDestinationScores(
                    candidates,
                    demandPlanet,
                    manufacturingType,
                    buildingType,
                    availableEnergy
                )
                .OrderByDescending(candidate => candidate.Score)
                .ThenBy(candidate => candidate.Planet.InstanceID, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Scores the requested planet against all eligible destinations in its sector.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="availableEnergy">Returns currently available planetary energy.</param>
        /// <param name="destination">The eligible planet whose score is needed.</param>
        /// <returns>The destination score, or zero when it is ineligible.</returns>
        internal double ScoreDestination(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            Func<Planet, int> availableEnergy,
            Planet destination
        )
        {
            return EvaluateDestinationScores(
                    candidates,
                    demandPlanet,
                    manufacturingType,
                    buildingType,
                    availableEnergy,
                    destination
                )
                .FirstOrDefault()
                .Score;
        }

        /// <summary>
        /// Scores destinations using the maxima across the complete eligible set.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="availableEnergy">Returns currently available planetary energy.</param>
        /// <param name="destination">An optional destination to score on its own.</param>
        /// <returns>Scores in candidate order.</returns>
        private IEnumerable<(Planet Planet, double Score)> EvaluateDestinationScores(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            Func<Planet, int> availableEnergy,
            Planet destination = null
        )
        {
            if (candidates == null || candidates.Count == 0)
                yield break;

            double highestProductionRate = 0;
            double highestPlanetValue = 0;
            int highestAvailableEnergy = 0;
            int highestUnminedResourceCount = 0;
            double greatestDistance = 0;
            Dictionary<string, int> availableEnergyByPlanet = new(StringComparer.Ordinal);
            foreach (Planet candidate in candidates)
            {
                int candidateAvailableEnergy = availableEnergy(candidate);
                availableEnergyByPlanet[candidate.InstanceID] = candidateAvailableEnergy;
                highestProductionRate = Math.Max(
                    highestProductionRate,
                    _context.Assessment.GetPlanetProductionRate(candidate, manufacturingType)
                );
                highestPlanetValue = Math.Max(
                    highestPlanetValue,
                    _context.Assessment.GetPlanetValue(candidate)
                );
                highestAvailableEnergy = Math.Max(highestAvailableEnergy, candidateAvailableEnergy);
                highestUnminedResourceCount = Math.Max(
                    highestUnminedResourceCount,
                    GetUnminedResourceCount(candidate)
                );
                if (demandPlanet != null)
                    greatestDistance = Math.Max(
                        greatestDistance,
                        demandPlanet.GetRawDistanceTo(candidate)
                    );
            }

            foreach (Planet candidate in candidates)
            {
                if (destination != null && candidate != destination)
                    continue;
                yield return (
                    candidate,
                    Score(
                        candidate,
                        demandPlanet,
                        manufacturingType,
                        buildingType,
                        availableEnergyByPlanet[candidate.InstanceID],
                        highestProductionRate,
                        highestPlanetValue,
                        highestAvailableEnergy,
                        highestUnminedResourceCount,
                        greatestDistance
                    )
                );
            }
        }

        /// <summary>
        /// Ranks hub capacity and same-type commitments ahead of facility specialization.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="targetCount">The completed hub size the destination must support.</param>
        /// <param name="availableEnergy">Returns currently available planetary energy.</param>
        /// <returns>Destinations ordered from the strongest hub assignment to the weakest.</returns>
        public IReadOnlyList<Planet> RankHubDestinations(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            int targetCount,
            Func<Planet, int> availableEnergy
        )
        {
            return ScoreDestinations(
                    candidates,
                    demandPlanet,
                    manufacturingType,
                    buildingType,
                    availableEnergy
                )
                .OrderBy(candidate =>
                    GetHubRank(
                        candidate.Planet,
                        candidate.Score,
                        buildingType,
                        targetCount,
                        availableEnergy
                    )
                )
                .Select(candidate => candidate.Planet)
                .ToList();
        }

        /// <summary>
        /// Selects the highest-ranked hub without sorting the remaining destinations.
        /// </summary>
        /// <param name="candidates">Eligible destination planets.</param>
        /// <param name="demandPlanet">The planet whose demand prompted expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="targetCount">The completed hub size the destination must support.</param>
        /// <param name="availableEnergy">Returns currently available planetary energy.</param>
        /// <returns>The preferred hub, or null when no site qualifies.</returns>
        internal Planet SelectHubDestination(
            IReadOnlyList<Planet> candidates,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            int targetCount,
            Func<Planet, int> availableEnergy
        )
        {
            Planet best = null;
            HubRank bestRank = default;
            foreach (
                (Planet planet, double score) in EvaluateDestinationScores(
                    candidates,
                    demandPlanet,
                    manufacturingType,
                    buildingType,
                    availableEnergy
                )
            )
            {
                HubRank rank = GetHubRank(
                    planet,
                    score,
                    buildingType,
                    targetCount,
                    availableEnergy
                );
                if (best != null && rank.CompareTo(bestRank) >= 0)
                    continue;
                best = planet;
                bestRank = rank;
            }

            return best;
        }

        /// <summary>
        /// Computes the capacity and specialization keys for a hub candidate.
        /// </summary>
        /// <param name="planet">The candidate destination.</param>
        /// <param name="score">The normalized placement score.</param>
        /// <param name="buildingType">The facility category being placed.</param>
        /// <param name="targetCount">The desired hub size.</param>
        /// <param name="availableEnergy">Returns currently available planetary energy.</param>
        /// <returns>The hub comparison keys.</returns>
        private HubRank GetHubRank(
            Planet planet,
            double score,
            BuildingType buildingType,
            int targetCount,
            Func<Planet, int> availableEnergy
        )
        {
            int existingCount = _context.Assessment.GetPlanetBuildingCount(planet, buildingType);
            int freeEnergy = Math.Max(0, availableEnergy?.Invoke(planet) ?? 0);
            int targetFacilityCount = Math.Max(
                existingCount,
                _context.StrategicPlan.GetAllocatedInfrastructureTarget(planet, buildingType)
            );
            int otherFacilityCount = GetOtherProductionFacilityCount(planet, buildingType);
            int assignmentTier =
                otherFacilityCount == 0 ? 0
                : targetFacilityCount > 0 ? 1
                : 2;
            return new HubRank(
                Math.Min(Math.Max(0, targetCount), existingCount + freeEnergy),
                existingCount,
                assignmentTier,
                otherFacilityCount,
                score,
                planet.InstanceID
            );
        }

        /// <summary>
        /// Returns production facilities on a planet that belong to other manufacturing categories.
        /// </summary>
        /// <param name="planet">The candidate destination.</param>
        /// <param name="buildingType">The facility category being placed.</param>
        /// <returns>The number of construction, ship, and training facilities from other categories.</returns>
        private int GetOtherProductionFacilityCount(Planet planet, BuildingType buildingType)
        {
            if (planet == null)
                return 0;

            int count = 0;
            foreach (BuildingType type in _productionFacilityTypes)
            {
                if (type != buildingType)
                    count = checked(
                        count
                        + Math.Max(
                            _context.Assessment.GetPlanetBuildingCount(planet, type),
                            _context.StrategicPlan.GetAllocatedInfrastructureTarget(planet, type)
                        )
                    );
            }

            return count;
        }

        /// <summary>
        /// Contains the capacity, specialization, utility, and deterministic tie keys for a hub.
        /// </summary>
        private readonly struct HubRank : IComparable<HubRank>
        {
            private readonly int _achievableCount;
            private readonly int _existingCount;
            private readonly int _assignmentTier;
            private readonly int _otherCount;
            private readonly double _score;
            private readonly string _planetId;

            /// <summary>
            /// Creates the rank for one eligible hub.
            /// </summary>
            /// <param name="achievableCount">Facilities the planet could host, capped at the target.</param>
            /// <param name="existingCount">Existing facilities of the requested type.</param>
            /// <param name="assignmentTier">Compatibility with existing and allocated facilities.</param>
            /// <param name="otherCount">Other production facilities on the planet.</param>
            /// <param name="score">Normalized placement utility.</param>
            /// <param name="planetId">The deterministic tie key.</param>
            public HubRank(
                int achievableCount,
                int existingCount,
                int assignmentTier,
                int otherCount,
                double score,
                string planetId
            )
            {
                _achievableCount = achievableCount;
                _existingCount = existingCount;
                _assignmentTier = assignmentTier;
                _otherCount = otherCount;
                _score = score;
                _planetId = planetId;
            }

            /// <summary>
            /// Compares two hubs in preferred order.
            /// </summary>
            /// <param name="other">The hub to compare with this one.</param>
            /// <returns>A negative value when this hub is preferred.</returns>
            public int CompareTo(HubRank other)
            {
                int order = other._achievableCount.CompareTo(_achievableCount);
                if (order != 0)
                    return order;
                order = other._existingCount.CompareTo(_existingCount);
                if (order != 0)
                    return order;
                order = _assignmentTier.CompareTo(other._assignmentTier);
                if (order != 0)
                    return order;
                order = _otherCount.CompareTo(other._otherCount);
                if (order != 0)
                    return order;
                order = other._score.CompareTo(_score);
                return order != 0
                    ? order
                    : StringComparer.Ordinal.Compare(_planetId, other._planetId);
            }
        }

        /// <summary>
        /// Returns the weighted strategic value of one facility destination.
        /// </summary>
        /// <param name="planet">The candidate planet.</param>
        /// <param name="demandPlanet">The planet whose demand prompted expansion.</param>
        /// <param name="manufacturingType">The manufacturing category being expanded.</param>
        /// <param name="buildingType">The production-facility type being expanded.</param>
        /// <param name="availableEnergy">Energy available after defensive reserves.</param>
        /// <param name="highestProductionRate">The strongest candidate production rate.</param>
        /// <param name="highestPlanetValue">The strongest candidate strategic value.</param>
        /// <param name="highestAvailableEnergy">The greatest candidate available energy.</param>
        /// <param name="highestUnminedResourceCount">The greatest candidate unmined resource count.</param>
        /// <param name="greatestDistance">The greatest distance from the demand destination.</param>
        /// <returns>The weighted placement score.</returns>
        private double Score(
            Planet planet,
            Planet demandPlanet,
            ManufacturingType manufacturingType,
            BuildingType buildingType,
            int availableEnergy,
            double highestProductionRate,
            double highestPlanetValue,
            int highestAvailableEnergy,
            int highestUnminedResourceCount,
            double greatestDistance
        )
        {
            GameConfig.AIInfrastructureConfig config = _context.Game.Config.AI.Infrastructure;
            GameConfig.AIInfrastructurePlacementUtilityConfig utility = config.PlacementUtility;
            string systemId = _context.Assessment.GetPlanetSystemId(planet);
            int systemFacilityCount = _facilityCountsBySystem.TryGetValue(systemId, out int count)
                ? count
                : 0;
            double systemControl =
                _ownedPlanetCountsBySystem.TryGetValue(systemId, out int ownedCount)
                && _knownPlanetCountsBySystem.TryGetValue(systemId, out int knownCount)
                    ? (double)ownedCount / Math.Max(1, knownCount)
                    : 0;
            double proximity =
                demandPlanet == null || greatestDistance <= 0
                    ? 1
                    : 1 - demandPlanet.GetRawDistanceTo(planet) / greatestDistance;
            AIUtilityScore score = new AIUtilityScore();
            score.Add(systemFacilityCount == 0 ? 1 : 0, utility.SystemCoverage);
            GameConfig.AIConsiderationConfig hub =
                manufacturingType == ManufacturingType.Building
                    ? utility.ConstructionHub
                    : utility.ExistingHub;
            score.Add(
                AIUtility.Fulfillment(
                    _context.Assessment.GetPlanetProductionRate(planet, manufacturingType),
                    highestProductionRate
                ),
                hub
            );
            if (buildingType == BuildingType.TrainingFacility)
                score.Add(
                    _context.Assessment.GetPlanetProductionFacilityCount(
                        planet,
                        ManufacturingType.Troop
                    ) == 1
                        ? 1
                        : 0,
                    utility.SecondTrainingFacility
                );
            score.Add(
                AIUtility.Fulfillment(availableEnergy, highestAvailableEnergy),
                utility.AvailableEnergy
            );
            score.Add(
                AIUtility.Fulfillment(
                    _context.Assessment.GetPlanetValue(planet),
                    highestPlanetValue
                ),
                utility.PlanetValue
            );
            score.Add(systemControl, utility.SystemSecurity);
            score.Add(proximity, utility.DemandProximity);

            if (manufacturingType != ManufacturingType.Building)
                score.AddCost(
                    AIUtility.Fulfillment(
                        GetUnminedResourceCount(planet),
                        highestUnminedResourceCount
                    ),
                    utility.ResourceOpportunityCost
                );

            return score.Value;
        }

        /// <summary>
        /// Adds one planet to a system count.
        /// </summary>
        /// <param name="counts">System counts to update.</param>
        /// <param name="systemId">The containing system identifier.</param>
        private static void Increment(IDictionary<string, int> counts, string systemId)
        {
            counts[systemId] = counts.TryGetValue(systemId, out int count) ? count + 1 : 1;
        }

        /// <summary>
        /// Adds a planet's projected facilities and remaining resource capacity to the turn index.
        /// </summary>
        /// <param name="planet">The owned planet to index.</param>
        /// <param name="systemId">The containing system identifier.</param>
        private void IndexInfrastructure(Planet planet, string systemId)
        {
            int facilityCount = 0;
            int mineCount = 0;
            foreach (Building building in _context.Assessment.GetPlanetBuildings(planet))
            {
                switch (building.GetBuildingType())
                {
                    case BuildingType.ConstructionFacility:
                    case BuildingType.Shipyard:
                    case BuildingType.TrainingFacility:
                        facilityCount++;
                        break;
                    case BuildingType.Mine:
                        mineCount++;
                        break;
                }
            }

            if (facilityCount > 0)
            {
                _facilityCountsBySystem[systemId] = _facilityCountsBySystem.TryGetValue(
                    systemId,
                    out int existingCount
                )
                    ? existingCount + facilityCount
                    : facilityCount;
            }

            _unminedResourceCountsByPlanet[planet.InstanceID] = Math.Max(
                0,
                planet.GetRawResourceNodes() - mineCount
            );
        }

        /// <summary>
        /// Returns the indexed unmined resource capacity for a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The unmined resource node count.</returns>
        private int GetUnminedResourceCount(Planet planet)
        {
            return
                planet != null
                && _unminedResourceCountsByPlanet.TryGetValue(planet.InstanceID, out int count)
                ? count
                : 0;
        }
    }
}
