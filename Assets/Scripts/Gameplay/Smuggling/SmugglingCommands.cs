using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Maintains sector smuggling and redirects stolen resource output to its beneficiary.
    /// </summary>
    public sealed class SmugglingCommands
    {
        private const int _percentScale = 100;

        private readonly GameRoot _game;
        private readonly ProbabilityTable _lossPercentByMinimumSupport;
        private readonly Dictionary<string, PlanetSmugglingState> _states = new Dictionary<
            string,
            PlanetSmugglingState
        >(StringComparer.Ordinal);

        private readonly Dictionary<string, PlanetSmugglingState> _productionStates = new(
            StringComparer.Ordinal
        );

        /// <summary>
        /// Starts the production phase with fresh derived rates, computed once per producing planet.
        /// </summary>
        internal void BeginProduction() => _productionStates.Clear();

        private sealed class PlanetSmugglingState
        {
            public int DiversionPercent { get; set; }
            public string ControllerInstanceID { get; set; }
            public string BeneficiaryInstanceID { get; set; }
        }

        /// <summary>
        /// Creates a smuggling sector for the supplied game.
        /// </summary>
        /// <param name="game">The current game state.</param>
        public SmugglingCommands(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            EnsureConfigIsValid(_game.Config?.Smuggling);
            _lossPercentByMinimumSupport = new ProbabilityTable(
                _game.Config.Smuggling.LossPercentByMinimumSupport
            );
            InitializeStates();
        }

        /// <summary>
        /// Ensures config is valid.
        /// </summary>
        /// <param name="config">The config.</param>
        private static void EnsureConfigIsValid(GameConfig.SmugglingConfig config)
        {
            if (config == null)
                throw new InvalidOperationException("Smuggling configuration is required.");
            if (
                config.LossPercentByMinimumSupport == null
                || config.LossPercentByMinimumSupport.Count == 0
            )
                throw new InvalidOperationException(
                    "Smuggling requires at least one support-loss threshold."
                );
            if (
                config.LossPercentByMinimumSupport.Any(entry =>
                    entry.Key is < 0 or > _percentScale || entry.Value is < 0 or > _percentScale
                )
            )
                throw new InvalidOperationException(
                    "Smuggling loss percentages must be between zero and 100."
                );
            if (
                config.CapitalShipSuppression < 0
                || config.StarfighterSuppression < 0
                || config.RegimentSuppression < 0
            )
                throw new InvalidOperationException(
                    "Smuggling suppression values cannot be negative."
                );
            if (config.BeneficiaryMinimumSupport is < 0 or > _percentScale)
                throw new InvalidOperationException(
                    "Smuggling beneficiary minimum support must be between zero and 100."
                );
        }

        /// <summary>
        /// Rebuilds derived smuggling state without emitting start notifications after loading.
        /// </summary>
        private void InitializeStates()
        {
            foreach (
                Planet planet in _game
                    .GetGalaxyMap()
                    .GetChildren<PlanetSector>()
                    .SelectMany(sector => sector.GetChildren<Planet>())
            )
            {
                Faction controller = FindFaction(planet.OwnerInstanceID);
                Faction beneficiary = FindBeneficiary(planet, controller);
                int percent = CalculatePercent(planet, controller, beneficiary);
                if (percent <= 0)
                    continue;

                _states[planet.InstanceID] = new PlanetSmugglingState
                {
                    DiversionPercent = percent,
                    ControllerInstanceID = controller.InstanceID,
                    BeneficiaryInstanceID = beneficiary.InstanceID,
                };
            }
        }

        /// <summary>
        /// Applies the per-resource smuggling roll to completed output.
        /// </summary>
        /// <param name="controller">The faction that ordinarily receives production.</param>
        /// <param name="facility">The facility producing the resource.</param>
        /// <returns>The controlling faction or the faction benefiting from smuggling.</returns>
        internal Faction ResolveProductionRecipient(Faction controller, Building facility)
        {
            (Faction beneficiary, int divertedQuantity) = ResolveProductionBatch(facility, 1);
            return divertedQuantity == 1 ? beneficiary : controller;
        }

        /// <summary>
        /// Rolls smuggling for a completed production batch and returns its diverted portion.
        /// </summary>
        /// <param name="facility">The facility whose production is being completed.</param>
        /// <param name="quantity">The number of completed resources.</param>
        /// <returns>The beneficiary and number of resources diverted to it.</returns>
        internal (Faction Beneficiary, int DivertedQuantity) ResolveProductionBatch(
            Building facility,
            int quantity
        )
        {
            Planet planet = facility?.GetParentOfType<Planet>();
            if (quantity <= 0 || planet == null)
                return (null, 0);
            if (!_productionStates.TryGetValue(planet.InstanceID, out PlanetSmugglingState state))
            {
                state = CalculateSmugglingState(planet);
                _productionStates.Add(planet.InstanceID, state);
            }
            if (state == null || state.DiversionPercent <= 0)
                return (null, 0);

            Faction beneficiary = FindFaction(state.BeneficiaryInstanceID);
            int divertedQuantity = 0;
            for (int index = 0; index < quantity; index++)
            {
                bool diverted = _game.Random.NextInt(0, _percentScale) < state.DiversionPercent;
                if (diverted && beneficiary != null)
                    divertedQuantity++;
            }

            return (beneficiary, divertedQuantity);
        }

        /// <summary>
        /// Reconciles one planet's smuggling state and emits changes.
        /// </summary>
        /// <param name="planet">The planet to reconcile.</param>
        /// <param name="results">The result collection receiving changes.</param>
        internal void RefreshPlanet(Planet planet, List<GameResult> results)
        {
            _productionStates.Remove(planet.InstanceID);
            _states.TryGetValue(planet.InstanceID, out PlanetSmugglingState previous);
            PlanetSmugglingState current = CalculateSmugglingState(planet);

            if (!IsSameRelationship(previous, current))
            {
                if (previous != null)
                    RecordSmugglingEnded(results, planet, previous);
                if (current != null)
                    RecordSmugglingStarted(results, planet, current);
            }
            else if (previous != null && previous.DiversionPercent != current.DiversionPercent)
            {
                RecordDiversionChanged(
                    results,
                    planet,
                    current,
                    previous.DiversionPercent,
                    current.DiversionPercent
                );
            }

            if (current == null)
                _states.Remove(planet.InstanceID);
            else
                _states[planet.InstanceID] = current;
        }

        /// <summary>
        /// Calculates the current smuggling relationship for a planet, or null when no output is diverted.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <returns>The calculated smuggling state.</returns>
        private PlanetSmugglingState CalculateSmugglingState(Planet planet)
        {
            Faction controller = FindFaction(planet.OwnerInstanceID);
            Faction beneficiary = FindBeneficiary(planet, controller);
            int diversionPercent = CalculatePercent(planet, controller, beneficiary);
            return diversionPercent <= 0
                ? null
                : new PlanetSmugglingState
                {
                    DiversionPercent = diversionPercent,
                    ControllerInstanceID = controller.InstanceID,
                    BeneficiaryInstanceID = beneficiary.InstanceID,
                };
        }

        /// <summary>
        /// Returns whether two states describe smuggling between the same controlling and beneficiary factions.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>True when the same relationship condition is met; otherwise false.</returns>
        private static bool IsSameRelationship(
            PlanetSmugglingState left,
            PlanetSmugglingState right
        ) =>
            left == null && right == null
            || left != null
                && right != null
                && left.ControllerInstanceID == right.ControllerInstanceID
                && left.BeneficiaryInstanceID == right.BeneficiaryInstanceID;

        /// <summary>
        /// Records the beginning of resource diversion for a controller and beneficiary.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="state">The state.</param>
        private void RecordSmugglingStarted(
            List<GameResult> results,
            Planet planet,
            PlanetSmugglingState state
        )
        {
            RecordDiversionChanged(results, planet, state, 0, state.DiversionPercent);
            results.Add(
                new SmugglingChangedResult
                {
                    Planet = planet,
                    Controller = FindFaction(state.ControllerInstanceID),
                    Beneficiary = FindFaction(state.BeneficiaryInstanceID),
                    OldPercent = 0,
                    NewPercent = state.DiversionPercent,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Records the end of resource diversion for a controller and beneficiary.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="state">The state.</param>
        private void RecordSmugglingEnded(
            List<GameResult> results,
            Planet planet,
            PlanetSmugglingState state
        )
        {
            RecordDiversionChanged(results, planet, state, state.DiversionPercent, 0);
            results.Add(
                new SmugglingChangedResult
                {
                    Planet = planet,
                    Controller = FindFaction(state.ControllerInstanceID),
                    Beneficiary = FindFaction(state.BeneficiaryInstanceID),
                    OldPercent = state.DiversionPercent,
                    NewPercent = 0,
                    EndedByOwnershipChange = planet.OwnerInstanceID != state.ControllerInstanceID,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Records a numeric diversion change without implying that the smuggling relationship changed.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="state">The state.</param>
        /// <param name="oldPercent">The old percent.</param>
        /// <param name="newPercent">The new percent.</param>
        private void RecordDiversionChanged(
            ICollection<GameResult> results,
            Planet planet,
            PlanetSmugglingState state,
            int oldPercent,
            int newPercent
        )
        {
            results.Add(
                new PlanetStatChangedResult
                {
                    Planet = planet,
                    Faction = FindFaction(state.ControllerInstanceID),
                    Category = PlanetChangeCategory.Smuggling,
                    OldValue = oldPercent,
                    NewValue = newPercent,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Calculates smuggling after support and garrison suppression.
        /// </summary>
        /// <param name="planet">The planet being evaluated.</param>
        /// <param name="controller">The faction controlling production.</param>
        /// <param name="beneficiary">The strongest opposing beneficiary.</param>
        /// <returns>The clamped resource-diversion percentage.</returns>
        private int CalculatePercent(Planet planet, Faction controller, Faction beneficiary)
        {
            if (
                controller == null
                || beneficiary == null
                || !planet.IsActive()
                || !planet.IsColonized
                || planet.IsDestroyed
            )
                return 0;

            GameConfig.SmugglingConfig config = _game.Config.Smuggling;

            // Original-game rule: smuggled output only reaches a faction positioned to receive
            // it. The beneficiary needs popular support high enough on the planet and at least
            // one of its own stationary fleets in orbit; without one, the resources stay with
            // the controller and no smuggling relationship exists.
            if (planet.GetPopularSupport(beneficiary.InstanceID) < config.BeneficiaryMinimumSupport)
                return 0;
            if (!HasStationaryFleet(planet, beneficiary.InstanceID))
                return 0;

            int support = planet.GetPopularSupport(controller.InstanceID);
            Fleet[] fleets = planet
                .GetChildren<Fleet>()
                .Where(fleet =>
                    fleet.OwnerInstanceID == controller.InstanceID && fleet.Movement == null
                )
                .ToArray();
            if (
                fleets
                    .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                    .Any(ship => IsOperational(ship) && ship.CanDestroyPlanets)
            )
                return 0;

            int percent = _lossPercentByMinimumSupport.Lookup(support);
            int capitalShips = fleets.Sum(fleet => fleet.GetOperationalCapitalShipCount());
            int starfighters = GetStationedStarfighters(planet, controller.InstanceID).Count();
            int regiments = GetStationedRegiments(planet, controller.InstanceID).Count();

            return Math.Clamp(
                percent
                    - capitalShips * config.CapitalShipSuppression
                    - starfighters * config.StarfighterSuppression
                    - regiments * config.RegimentSuppression,
                0,
                _percentScale
            );
        }

        /// <summary>
        /// Returns whether the faction parks at least one stationary fleet in orbit of the planet.
        /// </summary>
        /// <param name="planet">The planet being evaluated.</param>
        /// <param name="ownerInstanceID">The faction instance id to check.</param>
        /// <returns>True when the faction has a stationary fleet in orbit.</returns>
        private static bool HasStationaryFleet(Planet planet, string ownerInstanceID) =>
            planet
                .GetChildren<Fleet>()
                .Any(fleet => fleet.OwnerInstanceID == ownerInstanceID && fleet.Movement == null);

        /// <summary>
        /// Returns completed, stationary starfighters owned by the controller that are stationed
        /// directly on the planet.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="controllerInstanceID">The controller instance id.</param>
        /// <returns>The requested stationed starfighters.</returns>
        private static IEnumerable<Starfighter> GetStationedStarfighters(
            Planet planet,
            string controllerInstanceID
        ) =>
            planet
                .GetChildren<Starfighter>()
                .Where(starfighter =>
                    starfighter.OwnerInstanceID == controllerInstanceID
                    && starfighter.ManufacturingStatus == ManufacturingStatus.Complete
                    && starfighter.Movement == null
                );

        /// <summary>
        /// Returns completed, stationary regiments owned by the controller that are stationed
        /// directly on the planet.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="controllerInstanceID">The controller instance id.</param>
        /// <returns>The requested stationed regiments.</returns>
        private static IEnumerable<Regiment> GetStationedRegiments(
            Planet planet,
            string controllerInstanceID
        ) =>
            planet
                .GetChildren<Regiment>()
                .Where(regiment =>
                    regiment.OwnerInstanceID == controllerInstanceID
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                );

        /// <summary>
        /// Selects the opposing faction with the strongest local support.
        /// </summary>
        /// <param name="planet">The planet being evaluated.</param>
        /// <param name="controller">The current controlling faction.</param>
        /// <returns>The deterministic beneficiary, or null without a controller.</returns>
        private Faction FindBeneficiary(Planet planet, Faction controller)
        {
            if (controller == null)
                return null;

            return _game
                .GetFactions()
                .Where(faction => faction.InstanceID != controller.InstanceID)
                .OrderByDescending(faction => planet.GetPopularSupport(faction.InstanceID))
                .ThenBy(faction => faction.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Resolves a faction by stable instance ID.
        /// </summary>
        /// <param name="instanceId">The faction instance ID.</param>
        /// <returns>The matching faction, or null.</returns>
        private Faction FindFaction(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId))
                return null;

            return _game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceId);
        }

        /// <summary>
        /// Returns whether a capital ship is complete and stationary.
        /// </summary>
        /// <param name="ship">The ship to inspect.</param>
        /// <returns>True when the ship can suppress smuggling.</returns>
        private static bool IsOperational(CapitalShip ship)
        {
            return ship.ManufacturingStatus == ManufacturingStatus.Complete
                && ship.Movement == null;
        }
    }
}
