using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Logging;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Routes garrison, support, and ownership changes to planetary control operations.
    /// </summary>
    public sealed class PlanetaryControlObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private readonly PlanetaryControlCommands _commands;
        private readonly MovementCommands _movement;
        private readonly PlanetaryControlQueries _queries;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly ConditionalWeakTable<
            PlanetOwnershipChangedResult,
            PendingOwnershipChange
        > _transitionResults = new();
        private IDisposable[] _subscriptions;
        private int _pendingOwnershipChanges;
        private readonly List<Officer> _waitingOfficers = new();
        private GameResultBus _results;
        private IDisposable _evacuationSubscription;

        /// <summary>
        /// Gets whether an ownership-changing operation still owes its returned fact to the result bus.
        /// </summary>
        internal bool HasPendingOwnershipChanges => _pendingOwnershipChanges != 0;

        /// <summary>
        /// Creates the planetary control listener.
        /// </summary>
        /// <param name="game">The active game state and planetary-control configuration.</param>
        /// <param name="commands">The ownership and support operations.</param>
        /// <param name="movement">The movement operations used to evacuate displaced units.</param>
        /// <param name="queries">The planetary-control state queries.</param>
        /// <param name="blockadeTransitionResolver">Resolves blockade changes after control transitions.</param>
        public PlanetaryControlObserver(
            GameRoot game,
            PlanetaryControlCommands commands,
            MovementCommands movement,
            PlanetaryControlQueries queries,
            BlockadeTransitionResolver blockadeTransitionResolver = null
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _movement = movement ?? throw new ArgumentNullException(nameof(movement));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _blockadeTransitionResolver =
                blockadeTransitionResolver ?? new BlockadeTransitionResolver(game);
        }

        /// <summary>
        /// Registers garrison, support, and ownership callbacks with the result bus.
        /// </summary>
        /// <param name="results">The bus that delivers garrison, support, and ownership changes.</param>
        public void Connect(GameResultBus results)
        {
            if (_subscriptions != null)
                throw new InvalidOperationException(
                    "Planetary control observer is already connected."
                );
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _subscriptions = new IDisposable[]
            {
                results.Subscribe<BombardmentCompletedResult>(HandleResults),
                results.Subscribe<PlanetGarrisonChangedResult>(HandleResults),
                results.Subscribe<PopularSupportShiftResult>(HandleResults),
                results.Subscribe<PlanetOwnershipChangedResult>(HandleResults),
                results.Subscribe<HeadquartersDestroyedResult>(ApplyHeadquartersLosses),
                results.Observe<GameResult>(CompleteBombardmentResults),
            };
            _results = results;
            foreach (Officer officer in _game.RegisteredOfficers)
                if (officer.PendingEvacuationPlanetInstanceID != null)
                    WaitForOrbit(officer, officer.PendingEvacuationPlanetInstanceID);
        }

        /// <summary>
        /// Stops receiving garrison, support, and ownership changes.
        /// </summary>
        public void Dispose()
        {
            _evacuationSubscription?.Dispose();
            foreach (IDisposable subscription in _subscriptions ?? Array.Empty<IDisposable>())
                subscription.Dispose();
        }

        /// <summary>
        /// Moves displaced units and records the officers present before control changes.
        /// </summary>
        /// <param name="change">The incoming ownership transition.</param>
        internal void ObserveOwnershipChange(PlanetOwnershipChangedResult change)
        {
            if (change?.Planet == null)
                return;

            PendingOwnershipChange pending = new() { DisplacementResults = new() };
            if (change.Planet.IsInUprising && change.NewOwner != null)
            {
                pending.DisplacementResults.Add(
                    new PlanetUprisingEndedResult
                    {
                        Planet = change.Planet,
                        Faction = change.NewOwner,
                        Tick = change.Tick,
                    }
                );
            }
            pending.Stationed = EvictDisplacedUnits(change, pending.DisplacementResults);
            _transitionResults.Add(change, pending);
            _pendingOwnershipChanges++;
        }

        /// <summary>
        /// Reconciles bombardment-driven garrison losses and records the resulting control change.
        /// </summary>
        /// <param name="results">The completed bombardments to inspect.</param>
        /// <returns>Any ownership changes caused by destroyed garrisons.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<BombardmentCompletedResult> results)
        {
            List<GameResult> controlResults = new List<GameResult>();
            if (results == null)
                return controlResults;

            foreach (BombardmentCompletedResult result in results)
            {
                if (result?.Planet == null)
                    continue;

                controlResults.AddRange(ApplyBombardmentSupport(result));
                if (result.DestroyedRegiments?.Count > 0)
                    ReconcileGarrisonChange(
                        result.Planet,
                        result.SourceEventInstanceID,
                        controlResults
                    );
            }

            return controlResults;
        }

        /// <summary>
        /// Records each bombardment's final ownership outcome after all reactions settle.
        /// </summary>
        /// <param name="results">The settled result batch.</param>
        private static void CompleteBombardmentResults(IReadOnlyList<GameResult> results)
        {
            if (results == null)
                return;

            List<PlanetOwnershipChangedResult> ownershipChanges = results
                .OfType<PlanetOwnershipChangedResult>()
                .ToList();
            foreach (
                BombardmentCompletedResult bombardment in results.OfType<BombardmentCompletedResult>()
            )
            {
                if (bombardment.PlanetDestroyed)
                {
                    bombardment.OwnershipChange = null;
                    continue;
                }

                List<PlanetOwnershipChangedResult> matchingChanges = ownershipChanges
                    .Where(change => change.Planet == bombardment.Planet)
                    .ToList();
                if (matchingChanges.Count == 0)
                    continue;

                PlanetOwnershipChangedResult first = matchingChanges[0];
                PlanetOwnershipChangedResult last = matchingChanges[^1];
                if (first.PreviousOwner?.InstanceID == last.NewOwner?.InstanceID)
                {
                    bombardment.OwnershipChange = null;
                    continue;
                }

                bombardment.OwnershipChange = new PlanetOwnershipChangedResult
                {
                    Planet = bombardment.Planet,
                    PreviousOwner = first.PreviousOwner,
                    NewOwner = last.NewOwner,
                    Reason = matchingChanges
                        .Select(change => change.Reason)
                        .LastOrDefault(reason => reason != PlanetOwnershipChangeReason.None),
                    Tick = first.Tick,
                    SourceEventInstanceID = first.SourceEventInstanceID,
                    ObserverFactionInstanceIDs = matchingChanges
                        .SelectMany(change =>
                            change.ObserverFactionInstanceIDs ?? new List<string>()
                        )
                        .Distinct()
                        .ToList(),
                };
            }
        }

        /// <summary>
        /// Reconciles planets whose active garrisons changed.
        /// </summary>
        /// <param name="results">The result batch to inspect.</param>
        /// <returns>Any ownership changes caused by the garrison changes.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<PlanetGarrisonChangedResult> results)
        {
            List<GameResult> controlResults = new List<GameResult>();
            if (results == null)
                return controlResults;

            // We reconcile the final garrison once per planet. The last departure
            // is the one that leaves the planet without a defending regiment.
            foreach (var changes in results.GroupBy(result => result?.Planet))
            {
                PlanetGarrisonChangedResult last = changes.Last();
                if (last.Planet != null)
                    ReconcileGarrisonChange(
                        last.Planet,
                        last.SourceEventInstanceID,
                        controlResults
                    );
            }

            return controlResults;
        }

        /// <summary>
        /// Applies support changes in their incoming batch order.
        /// </summary>
        /// <param name="results">The requested support shifts.</param>
        /// <returns>The completed stat and ownership changes.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<PopularSupportShiftResult> results)
        {
            List<GameResult> reactions = new List<GameResult>();
            if (results == null)
                return reactions;

            foreach (PopularSupportShiftResult result in results)
            {
                if (result == null)
                    continue;

                reactions.AddRange(ApplySupportShift(result));
            }

            return reactions;
        }

        /// <summary>
        /// Applies the defending faction's penalty once its mobile headquarters has been destroyed.
        /// </summary>
        /// <param name="losses">Headquarters destructions reported in this batch.</param>
        /// <returns>Support and control changes in the affected sectors.</returns>
        private List<GameResult> ApplyHeadquartersLosses(
            IReadOnlyList<HeadquartersDestroyedResult> losses
        )
        {
            List<GameResult> results = new();
            foreach (HeadquartersDestroyedResult loss in losses)
            {
                if (
                    loss.Defender?.Settings.Headquarters
                    is not { IsMobile: true, LossPenalty: > 0 } settings
                )
                    continue;

                Planet[] populated = GetPopulatedSectorPlanets(loss.Planet);
                if (populated != null)
                    ApplySectorSupportShift(
                        loss,
                        loss.Defender,
                        -settings.LossPenalty,
                        populated,
                        results
                    );
            }
            return results;
        }

        /// <summary>
        /// Applies sector support reactions in ownership-change order.
        /// </summary>
        /// <param name="results">The completed ownership changes.</param>
        /// <returns>Any ownership changes caused by the resulting support reactions.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<PlanetOwnershipChangedResult> results)
        {
            List<GameResult> reactions = new List<GameResult>();
            if (results == null)
                return reactions;

            // All pending transfers select their neighbors before any sector shift is applied.
            foreach (PlanetOwnershipChangedResult result in results)
                SelectSectorSupportRecipients(result);

            foreach (PlanetOwnershipChangedResult result in results)
                reactions.AddRange(ApplyOwnershipReaction(result));

            return reactions;
        }

        /// <summary>
        /// Resolves control after an active regiment garrison changes.
        /// </summary>
        /// <param name="planet">The planet whose garrison changed.</param>
        /// <param name="sourceEventInstanceID">The event responsible for the garrison change, if any.</param>
        /// <param name="results">The collection receiving the resulting ownership change.</param>
        private void ReconcileGarrisonChange(
            Planet planet,
            string sourceEventInstanceID,
            ICollection<GameResult> results
        )
        {
            if (planet.IsDestroyed)
                return;

            List<string> regimentOwners = _queries.GetActiveRegimentOwners(planet);
            PlanetOwnershipChangedResult change;
            if (planet.IsColonized)
            {
                Faction controller = _queries.GetPlanetController(planet, regimentOwners);
                change = _commands.ChangePlanetOwner(planet, controller);
                if (change != null && regimentOwners.Count == 0)
                    change.Reason = PlanetOwnershipChangeReason.GarrisonRemoved;
            }
            else
            {
                string ownerInstanceId = planet.GetOwnerInstanceID();
                if (
                    string.IsNullOrEmpty(ownerInstanceId)
                    || regimentOwners.Contains(ownerInstanceId)
                )
                    return;

                change = _commands.ClearPlanetOwnership(planet);
            }

            if (change == null)
                return;

            change.SourceEventInstanceID = sourceEventInstanceID;
            results.Add(change);
        }

        /// <summary>
        /// Applies political reactions to civilian destruction and destroyed planets.
        /// </summary>
        /// <param name="result">The completed bombardment to evaluate.</param>
        /// <returns>Ownership changes caused by the support penalties.</returns>
        private List<GameResult> ApplyBombardmentSupport(BombardmentCompletedResult result)
        {
            List<GameResult> results = new List<GameResult>();
            if (result.AttackingFaction == null)
                return results;

            if (result.PlanetDestroyed)
            {
                results.AddRange(
                    ApplyDirectBombardmentPenalty(result.Planet, result.AttackingFaction)
                );
                results.AddRange(ApplyDestroyedPlanetPenalty(result.AttackingFaction));
                return results;
            }

            bool damagedCivilianTarget =
                result.EnergyCapacityDamage > 0
                || result.RawResourceDamage > 0
                || result.DestroyedBuildings?.Any(BombardmentQueries.IsCivilianTarget) == true;
            if (!damagedCivilianTarget)
                return results;

            results.AddRange(ApplyDirectBombardmentPenalty(result.Planet, result.AttackingFaction));
            PlanetSector sector = result.Planet.GetParentOfType<PlanetSector>();
            if (sector == null)
                return results;

            int shift =
                sector.SectorType == PlanetSectorType.Core
                    ? result.AttackingFaction.Settings.CivilianBombardmentCoreSupportPenalty
                    : result.AttackingFaction.Settings.CivilianBombardmentOuterRimSupportPenalty;
            results.AddRange(
                ApplyBombardmentSupportShift(
                    sector
                        .GetChildren<Planet>()
                        .Where(planet => planet.IsPopulated() && !planet.IsDestroyed),
                    result.AttackingFaction,
                    shift
                )
            );
            return results;
        }

        /// <summary>
        /// Applies the direct popular-support penalty at a bombarded planet.
        /// </summary>
        /// <param name="planet">Planet receiving the support shift.</param>
        /// <param name="attacker">Faction responsible for the bombardment.</param>
        /// <returns>Ownership changes caused by the support shift.</returns>
        private List<GameResult> ApplyDirectBombardmentPenalty(Planet planet, Faction attacker)
        {
            return ApplyBombardmentSupportShift(
                new[] { planet },
                attacker,
                _game.Config.Combat.Bombardment.CivilianSupportPenalty
            );
        }

        /// <summary>
        /// Applies galaxy-wide popular-support penalties after a planet is destroyed.
        /// </summary>
        /// <param name="attacker">Faction responsible for destroying the planet.</param>
        /// <returns>Ownership changes caused by the support shifts.</returns>
        private List<GameResult> ApplyDestroyedPlanetPenalty(Faction attacker)
        {
            List<GameResult> results = new List<GameResult>();
            IEnumerable<Planet> corePlanets = _game
                .GetSceneNodesByType<PlanetSector>()
                .Where(sector => sector.SectorType == PlanetSectorType.Core)
                .SelectMany(sector => sector.GetChildren<Planet>())
                .Where(planet => planet.IsPopulated() && !planet.IsDestroyed);
            results.AddRange(
                ApplyBombardmentSupportShift(
                    corePlanets,
                    attacker,
                    _game.Config.Combat.Bombardment.DestroyPlanetCoreSupportPenalty
                )
            );

            IEnumerable<Planet> outerRimPlanets = _game
                .GetSceneNodesByType<PlanetSector>()
                .Where(sector => sector.SectorType == PlanetSectorType.OuterRim)
                .SelectMany(sector => sector.GetChildren<Planet>())
                .Where(planet => planet.IsPopulated() && !planet.IsDestroyed)
                .Where(planet =>
                    planet.GetPopularSupport(attacker.InstanceID)
                    < _game.Config.Combat.Bombardment.DestroyPlanetOuterRimSupportThreshold
                );
            results.AddRange(
                ApplyBombardmentSupportShift(
                    outerRimPlanets,
                    attacker,
                    _game.Config.Combat.Bombardment.DestroyPlanetOuterRimSupportPenalty
                )
            );
            return results;
        }

        /// <summary>
        /// Applies one bombardment support shift and reports resulting ownership changes.
        /// </summary>
        /// <param name="planets">Planets receiving the support shift.</param>
        /// <param name="faction">Faction whose support changes.</param>
        /// <param name="shift">Signed support adjustment.</param>
        /// <returns>Ownership changes caused by the support adjustment.</returns>
        private List<GameResult> ApplyBombardmentSupportShift(
            IEnumerable<Planet> planets,
            Faction faction,
            int shift
        )
        {
            List<GameResult> results = new List<GameResult>();
            if (planets == null || faction == null || shift == 0)
                return results;

            foreach (Planet planet in planets)
            {
                if (planet.IsDestroyed)
                    continue;

                int previousSupport = planet.GetPopularSupport(faction.InstanceID);
                Faction pendingClaim = _queries.GetPendingSupportClaim(planet);
                PlanetSupportChangedResult supportChange = _commands.ChangePopularSupport(
                    planet,
                    faction,
                    shift
                );
                if (supportChange != null)
                    results.Add(supportChange);
                if (previousSupport == planet.GetPopularSupport(faction.InstanceID))
                    continue;

                ReconcileSupportChange(planet, pendingClaim, _game.CurrentTick, results);
            }

            return results;
        }

        /// <summary>
        /// Applies one requested support shift and resolves its immediate control change.
        /// </summary>
        /// <param name="request">The requested support shift.</param>
        /// <returns>The completed stat and ownership changes.</returns>
        private List<GameResult> ApplySupportShift(PopularSupportShiftResult request)
        {
            List<GameResult> results = new List<GameResult>();
            if (request.Planet == null || request.Faction == null || request.Shift == 0)
                return results;

            int oldSupport = request.Planet.GetPopularSupport(request.Faction.InstanceID);
            Faction pendingClaim = _queries.GetPendingSupportClaim(request.Planet);
            PlanetSupportChangedResult supportChange = _commands.ChangePopularSupport(
                request.Planet,
                request.Faction,
                request.Shift
            );
            int newSupport = request.Planet.GetPopularSupport(request.Faction.InstanceID);
            if (oldSupport == newSupport)
            {
                if (supportChange != null)
                    results.Add(supportChange);
                return results;
            }

            results.Add(
                new PlanetStatChangedResult
                {
                    Planet = request.Planet,
                    Faction = request.Faction,
                    Category = PlanetChangeCategory.Loyalty,
                    OldValue = oldSupport,
                    NewValue = newSupport,
                    Tick = request.Tick,
                }
            );

            ReconcileSupportChange(request.Planet, pendingClaim, request.Tick, results);
            return results;
        }

        /// <summary>
        /// Resolves control and selects eligible neighbors before the next support change in the batch.
        /// The selected shifts are applied when the ownership result is published.
        /// </summary>
        /// <param name="planet">Planet whose support changed.</param>
        /// <param name="pendingClaim">The faction already eligible to claim the neutral planet before this change.</param>
        /// <param name="tick">Tick of the support change.</param>
        /// <param name="results">Results receiving any ownership change.</param>
        /// <param name="sourceEventInstanceID">Event responsible for a cascading transfer.</param>
        /// <param name="populated">Populated planets already identified for the same sector.</param>
        private void ReconcileSupportChange(
            Planet planet,
            Faction pendingClaim,
            int tick,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null,
            Planet[] populated = null
        )
        {
            Faction controller = _queries.GetPlanetController(planet);
            // Only a new claim belongs to this reaction. An existing claim is evaluated
            // on its planet's turn, after all support changes from this event settle.
            if (pendingClaim != null && controller == pendingClaim)
                return;

            PlanetOwnershipChangedResult change = _commands.ChangePlanetOwner(planet, controller);
            if (change == null)
                return;

            change.Reason = PlanetOwnershipChangeReason.PopularSupport;
            change.Tick = tick;
            change.SourceEventInstanceID = sourceEventInstanceID;
            SelectSectorSupportRecipients(change, populated);
            results.Add(change);
        }

        /// <summary>
        /// Applies the support reaction selected by a completed ownership change.
        /// </summary>
        /// <param name="change">The completed ownership change.</param>
        /// <returns>Any ownership changes caused by the support reaction.</returns>
        private List<GameResult> ApplyOwnershipReaction(PlanetOwnershipChangedResult change)
        {
            PendingOwnershipChange pending = TakeOwnershipTransition(change);
            if (change?.Planet == null || change.Planet.IsDestroyed)
                return new List<GameResult>();

            List<GameResult> results = pending?.DisplacementResults ?? new();
            List<Officer> stationed =
                pending?.DisplacementResults == null
                    ? EvictDisplacedUnits(change, results)
                    : pending.Stationed;
            // Resolve the departure only after the new controller is in place. A duel can
            // itself change control, and an assault must finish landing its garrison first.
            if (change.Planet.OwnerInstanceID == change.NewOwner?.InstanceID)
            {
                stationed ??= GetDisplacedOfficers(change);
                stationed.RemoveAll(officer =>
                    officer.GetParent() != change.Planet
                    || officer.OwnerInstanceID == change.Planet.OwnerInstanceID
                    || !IsStationedFreeOfficer(officer)
                );
                EvacuateStationedOfficers(change, stationed, results);
            }

            bool wasBlockaded = change.BlockadedFactionInstanceIDs?.Count > 0;
            BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                change.Planet,
                wasBlockaded
            );
            if (blockade != null)
            {
                blockade.SourceEventInstanceID = change.SourceEventInstanceID;
                results.Add(blockade);
            }

            bool applyControlShift =
                change.Reason != PlanetOwnershipChangeReason.PopularSupport
                || CanApplyControlSupportShift(change.PreviousOwner);
            if (pending?.Beneficiary == null)
                return results;

            if (applyControlShift)
                ApplySectorSupportShift(
                    change,
                    pending.Beneficiary,
                    pending.ControlShift,
                    pending.Populated,
                    results,
                    pending.ControlRecipients
                );

            // A fixed capital reacts independently of the ordinary control shift's tick limit.
            ApplySectorSupportShift(
                change,
                pending.Beneficiary,
                pending.CapitalShift,
                pending.Populated,
                results,
                pending.CapitalRecipients
            );
            return results;
        }

        /// <summary>
        /// Records which planets qualify at the time of a transfer, before queued support changes.
        /// </summary>
        /// <param name="change">The ownership change that may affect sector support.</param>
        /// <param name="populated">The same sector's populated planets during a cascade.</param>
        private void SelectSectorSupportRecipients(
            PlanetOwnershipChangedResult change,
            Planet[] populated = null
        )
        {
            if (change?.Planet == null || change.Planet.IsDestroyed)
                return;

            PendingOwnershipChange pending = _transitionResults.GetOrCreateValue(change);
            if (pending.Beneficiary != null)
                return;

            int controlShift = 0;
            if (change.Reason == PlanetOwnershipChangeReason.PopularSupport)
            {
                controlShift = _game.Config.SupportShift.ControlChangeSupportShift;
                if (change.PreviousOwner != null && change.NewOwner != null)
                    controlShift += _game.Config.SupportShift.ControlChangeSupportShift;
            }
            else if (change.Reason == PlanetOwnershipChangeReason.GarrisonRemoved)
            {
                controlShift = _game.Config.SupportShift.GarrisonRemovalSupportShift;
            }

            int capitalShift = 0;
            if (
                change.PreviousOwner?.InstanceID != change.NewOwner?.InstanceID
                && HeadquartersQueries.GetFixedHeadquartersFaction(_game, change.Planet) != null
            )
            {
                capitalShift =
                    (change.PreviousOwner?.Settings.FixedCapitalSupportShift ?? 0)
                    + (change.NewOwner?.Settings.FixedCapitalSupportShift ?? 0);
            }

            if (controlShift == 0 && capitalShift == 0)
                return;

            Faction beneficiary = change.NewOwner ?? GetOpposingFaction(change.PreviousOwner);
            populated ??= GetPopulatedSectorPlanets(change.Planet);
            if (beneficiary == null || populated == null)
                return;

            Faction displacedFaction = change.PreviousOwner ?? GetOpposingFaction(change.NewOwner);
            pending.Populated = populated;
            pending.Beneficiary = beneficiary;
            pending.CapitalShift = capitalShift;
            pending.ControlShift = controlShift;
            if (capitalShift != 0)
                pending.CapitalRecipients = populated
                    .Where(planet =>
                        displacedFaction == null
                        || planet.GetPopularSupport(displacedFaction.InstanceID)
                            < beneficiary.Settings.FixedCapitalOpposingSupportLimit
                    )
                    .ToArray();
            if (controlShift != 0)
                pending.ControlRecipients =
                    change.Reason == PlanetOwnershipChangeReason.PopularSupport
                    && displacedFaction != null
                        ? populated
                            .Where(planet =>
                                planet.GetOpposingPopularSupport(displacedFaction.InstanceID) != 0
                            )
                            .ToArray()
                        : populated;
        }

        /// <summary>
        /// Finds populated planets in the sector where a support change originated.
        /// </summary>
        /// <param name="planet">The location of the event, when known.</param>
        /// <returns>The populated planets, or null when the location has no sector.</returns>
        private static Planet[] GetPopulatedSectorPlanets(Planet planet) =>
            planet
                ?.GetParentOfType<PlanetSector>()
                ?.GetChildren<Planet>()
                .Where(candidate => candidate.IsPopulated())
                .ToArray();

        /// <summary>
        /// Applies a sector support change and reconciles control on each affected planet.
        /// </summary>
        /// <param name="cause">The result that caused the shift.</param>
        /// <param name="faction">The faction whose support changes.</param>
        /// <param name="shift">The support change before suppression.</param>
        /// <param name="populated">All populated planets in the sector, including those eligible for subsequent changes.</param>
        /// <param name="results">Support and ownership changes for the next reaction wave.</param>
        /// <param name="recipients">The eligible subset, or null to affect every populated planet.</param>
        private void ApplySectorSupportShift(
            GameResult cause,
            Faction faction,
            int shift,
            Planet[] populated,
            List<GameResult> results,
            Planet[] recipients = null
        )
        {
            foreach (Planet planet in recipients ?? populated)
            {
                Faction pendingClaim = _queries.GetPendingSupportClaim(planet);
                PlanetSupportChangedResult supportChange = _commands.ChangePopularSupport(
                    planet,
                    faction,
                    shift
                );
                if (supportChange == null)
                    continue;

                results.Add(supportChange);
                ReconcileSupportChange(
                    planet,
                    pendingClaim,
                    cause.Tick,
                    results,
                    cause.SourceEventInstanceID,
                    populated
                );
            }
        }

        /// <summary>
        /// Consumes the immediate displacement association even when the planet no longer exists.
        /// The counter makes incomplete ownership operations ineligible for checkpoints in constant time.
        /// </summary>
        /// <param name="change">The ownership fact being published.</param>
        /// <returns>The displacement and sector support selected for this change, if any.</returns>
        private PendingOwnershipChange TakeOwnershipTransition(PlanetOwnershipChangedResult change)
        {
            if (
                change == null
                || !_transitionResults.TryGetValue(change, out PendingOwnershipChange pending)
            )
                return null;
            _transitionResults.Remove(change);
            if (pending.DisplacementResults != null)
                _pendingOwnershipChanges--;
            return pending;
        }

        /// <summary>
        /// Evacuates units that cannot remain after a planet changes ownership.
        /// </summary>
        /// <param name="change">The completed ownership change.</param>
        /// <param name="results">The collection receiving destruction facts.</param>
        /// <returns>Officers present before diversion, or null for an assault still landing.</returns>
        private List<Officer> EvictDisplacedUnits(
            PlanetOwnershipChangedResult change,
            ICollection<GameResult> results
        )
        {
            string newOwnerInstanceId = change.NewOwner?.InstanceID;
            // A rejected diversion can clear an inbound officer's movement. Only officers
            // already on the surface when control changed face the departure encounter.
            List<Officer> stationed =
                change.Reason == PlanetOwnershipChangeReason.Assault
                    ? null
                    : GetDisplacedOfficers(change);
            List<IMovable> displacedUnits = change
                .Planet.GetChildren<IMovable>()
                .Where(unit =>
                    unit.GetOwnerInstanceID() != newOwnerInstanceId
                    && unit is not Fleet
                    && unit is not Building
                    && !IsStationedFreeOfficer(unit)
                )
                .ToList();

            HashSet<IMovable> evacuatedPersonnel = new();
            foreach (
                var party in displacedUnits
                    .Where(unit => !string.IsNullOrEmpty(unit.Movement?.MovementGroupID))
                    .GroupBy(unit =>
                        (
                            unit.Movement.MovementGroupID,
                            Owner: unit.GetOwnerInstanceID(),
                            unit.Movement.CurrentPosition
                        )
                    )
            )
                evacuatedPersonnel.UnionWith(
                    _movement.EvacuatePersonnelGroup(
                        party.ToList(),
                        results,
                        change.BlockadedFactionInstanceIDs == null
                            ? null
                            : change.BlockadedFactionInstanceIDs.Contains(party.Key.Owner)
                    )
                );

            foreach (IMovable unit in displacedUnits)
            {
                if (evacuatedPersonnel.Contains(unit))
                    continue;

                bool isStationedFighter = unit is Starfighter && unit.IsAtAssignedContainer();
                bool? opposingBlockadeAtDeparture =
                    change.BlockadedFactionInstanceIDs == null
                        ? null
                        : change.BlockadedFactionInstanceIDs.Contains(unit.GetOwnerInstanceID());
                if (
                    _movement.TryEvacuateToNearestFriendlyPlanet(
                        unit,
                        results,
                        force: !isStationedFighter,
                        opposingBlockadeAtDeparture: opposingBlockadeAtDeparture,
                        preferFriendlyPlanets: isStationedFighter,
                        noDestinationLogLevel: isStationedFighter
                            ? GameLogger.LogLevel.Debug
                            : GameLogger.LogLevel.Warning
                    )
                )
                    continue;

                if (unit is Officer officer && change.NewOwner != null)
                {
                    OfficerCaptureChangedResult capture = CaptiveStateTransition.Capture(
                        officer,
                        change.NewOwner,
                        capturingUnit: null,
                        change.Planet,
                        _game,
                        _game.Random,
                        change.Tick
                    );
                    if (capture != null)
                        results.Add(capture);
                    continue;
                }

                if (
                    unit is not (Starfighter or Regiment)
                    || change.NewOwner == null && !isStationedFighter
                )
                    continue;

                _game.DeleteNode(unit);
                results.Add(
                    new UnitDestroyedResult
                    {
                        DestroyedObject = unit,
                        Context = change.Planet,
                        Tick = change.Tick,
                    }
                );
            }

            return stationed;
        }

        /// <summary>
        /// Collects the free officers stationed at a planet whose control is changing.
        /// </summary>
        /// <param name="change">The transfer and incoming owner.</param>
        /// <returns>The officers displaced by this change in surface control.</returns>
        private static List<Officer> GetDisplacedOfficers(PlanetOwnershipChangedResult change) =>
            change
                .Planet.GetStationedUnits<Officer>()
                .Where(officer =>
                    officer.OwnerInstanceID != change.NewOwner?.InstanceID
                    && IsStationedFreeOfficer(officer)
                )
                .ToList();

        /// <summary>
        /// Starts the departure or defers it until orbital combat settles.
        /// </summary>
        /// <param name="change">The transfer, including the owner about to take control.</param>
        /// <param name="officers">The displaced officers already on the surface.</param>
        /// <param name="results">The collection receiving escape and custody results.</param>
        private void EvacuateStationedOfficers(
            PlanetOwnershipChangedResult change,
            List<Officer> officers,
            ICollection<GameResult> results
        )
        {
            Planet planet = change.Planet;
            if (officers.Count == 0)
                return;

            if (SpaceCombatQueries.HasContestedOrbit(planet))
            {
                foreach (Officer officer in officers)
                    WaitForOrbit(officer, planet.InstanceID);
                return;
            }

            _movement.EvacuateOfficers(officers, planet, change.NewOwner, results, change.Tick);
        }

        /// <summary>
        /// Tracks a pending departure through combat and reload without polling every planet.
        /// </summary>
        /// <param name="officer">The officer awaiting a departure route.</param>
        /// <param name="planetID">The system where the officer was displaced.</param>
        private void WaitForOrbit(Officer officer, string planetID)
        {
            officer.PendingEvacuationPlanetInstanceID = planetID;
            if (!_waitingOfficers.Contains(officer))
                _waitingOfficers.Add(officer);
            _evacuationSubscription ??= _results?.Subscribe<GameResult>(ResumeEvacuations);
        }

        /// <summary>
        /// Rechecks orders after the combat scan, including cancelled decisions and restored
        /// orders for which there is no battle result to publish.
        /// </summary>
        /// <returns>The departures and interceptions to settle with the movement phase.</returns>
        internal IReadOnlyList<GameResult> ReconcileEvacuations() =>
            _waitingOfficers.Count == 0 ? Array.Empty<GameResult>() : ResumeEvacuations(null);

        /// <summary>
        /// Drops invalid orders and resumes each party in the order its orbit cleared.
        /// </summary>
        /// <param name="results">Changes to local forces, or null after combat reconciliation.</param>
        /// <returns>The results of departures that can now proceed.</returns>
        private List<GameResult> ResumeEvacuations(IReadOnlyList<GameResult> results)
        {
            List<GameResult> reactions = new();
            HashSet<Planet> waiting = new();
            foreach (Officer officer in _waitingOfficers)
            {
                if (officer.GetParent() is Planet planet && IsWaitingToDepart(officer, planet))
                    waiting.Add(planet);
                else
                    officer.PendingEvacuationPlanetInstanceID = null;
            }

            // A save restores officers in scene order, which need not match loss order.
            // Without notifications, use the same planet order as the combat scan.
            IEnumerable<Planet> systems;
            if (results != null)
                systems = results.Select(GetSettlingOrbit).Where(waiting.Contains).Distinct();
            else
            {
                waiting.RemoveWhere(SpaceCombatQueries.HasContestedOrbit);
                systems =
                    waiting.Count <= 1
                        ? waiting
                        : _game.GetSceneNodesByType<Planet>().Where(waiting.Contains);
            }

            foreach (Planet planet in systems)
            {
                if (SpaceCombatQueries.HasContestedOrbit(planet))
                    continue;

                List<Officer> ready = planet
                    .GetStationedUnits<Officer>()
                    .Where(officer => IsWaitingToDepart(officer, planet))
                    .ToList();
                foreach (Officer officer in ready)
                    officer.PendingEvacuationPlanetInstanceID = null;
                if (ready.Count != 0)
                    _movement.EvacuateOfficers(
                        ready,
                        planet,
                        _queries.GetPlanetOwner(planet),
                        reactions,
                        _game.CurrentTick
                    );
            }

            _waitingOfficers.RemoveAll(officer =>
                officer.PendingEvacuationPlanetInstanceID == null
            );
            if (_waitingOfficers.Count == 0)
            {
                _evacuationSubscription.Dispose();
                _evacuationSubscription = null;
            }
            return reactions;
        }

        /// <summary>
        /// Checks a saved departure against the officer's current location and allegiance.
        /// </summary>
        /// <param name="officer">The officer on the surface.</param>
        /// <param name="planet">The officer's current planet.</param>
        /// <returns>True while the original order still applies.</returns>
        private static bool IsWaitingToDepart(Officer officer, Planet planet) =>
            !planet.IsDestroyed
            && officer.PendingEvacuationPlanetInstanceID == planet.InstanceID
            && officer.OwnerInstanceID != planet.OwnerInstanceID
            && IsStationedFreeOfficer(officer);

        /// <summary>
        /// Identifies a completed battle or a change that can remove a side without combat.
        /// Ship losses and survivor transfers are published before the final battle result.
        /// </summary>
        /// <param name="result">A published change to the local forces.</param>
        /// <returns>The planet to recheck, or null for an unrelated or intermediate result.</returns>
        private static Planet GetSettlingOrbit(GameResult result) =>
            result switch
            {
                SpaceCombatCompletedResult combat => combat.Planet,
                BombardmentCompletedResult bombardment => bombardment.Planet,
                GameObjectEnrouteResult { GameObject: Fleet or CapitalShip or Starfighter } move =>
                    move.PreviousPlanet,
                UnitPlacedResult { Unit: Fleet or CapitalShip or Starfighter } placement
                    when placement.Unit.GetParentOfType<Planet>() != placement.PreviousPlanet =>
                    placement.PreviousPlanet,
                UnitDestroyedResult
                {
                    Reason: not UnitDestructionReason.Combat,
                    DestroyedObject: Fleet or CapitalShip or Starfighter
                } loss => loss.Location ?? loss.Context as Planet,
                GameObjectScrappedResult { ScrappedObject: CapitalShip or Starfighter } scrap =>
                    scrap.Context as Planet,
                UnitOwnershipChangedResult { Unit: Fleet or CapitalShip or Starfighter } transfer =>
                    transfer.Location,
                SceneNodeActivationChangedResult { IsActive: false } activation =>
                    activation.Node?.GetParentOfType<Planet>(),
                _ => null,
            };

        /// <summary>
        /// Returns whether a surface officer can attempt to flee an occupation.
        /// </summary>
        /// <param name="unit">A unit directly stationed at the planet.</param>
        /// <returns>True for an active officer who is free and has no travel in progress.</returns>
        private static bool IsStationedFreeOfficer(IMovable unit) =>
            unit
                is Officer
                {
                    IsEnabled: true,
                    IsKilled: false,
                    IsCaptured: false,
                    IsRetired: false,
                    Movement: null
                };

        /// <summary>
        /// Limits support-driven cascades to one reaction per displaced faction each tick.
        /// </summary>
        /// <param name="previousOwner">The faction displaced by the ownership change.</param>
        /// <returns>True when the ownership change may trigger a support reaction.</returns>
        private bool CanApplyControlSupportShift(Faction previousOwner)
        {
            if (previousOwner == null)
                return true;

            if (previousOwner.LastControlSupportShiftTick == _game.CurrentTick)
                return false;
            previousOwner.LastControlSupportShiftTick = _game.CurrentTick;
            return true;
        }

        /// <summary>
        /// Returns the faction opposed to a displaced owner.
        /// </summary>
        /// <param name="previousOwner">The faction displaced by the ownership change.</param>
        /// <returns>The opposing faction, or null when none exists.</returns>
        private Faction GetOpposingFaction(Faction previousOwner)
        {
            return _game
                .GetFactions()
                .FirstOrDefault(candidate => candidate.InstanceID != previousOwner?.InstanceID);
        }

        /// <summary>
        /// Holds displacement and support recipients until the ownership change is published.
        /// </summary>
        private sealed class PendingOwnershipChange
        {
            internal List<GameResult> DisplacementResults { get; set; }
            internal List<Officer> Stationed { get; set; }
            internal Planet[] Populated { get; set; }
            internal Faction Beneficiary { get; set; }
            internal int ControlShift { get; set; }
            internal int CapitalShift { get; set; }
            internal Planet[] ControlRecipients { get; set; } = Array.Empty<Planet>();
            internal Planet[] CapitalRecipients { get; set; } = Array.Empty<Planet>();
        }
    }
}
