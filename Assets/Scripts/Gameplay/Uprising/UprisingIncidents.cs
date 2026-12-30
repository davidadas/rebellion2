using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Reveals incident intelligence and applies the rolled consequences in order.
    /// </summary>
    internal sealed class UprisingIncidents
    {
        private readonly DuelResolver _duelResolver;
        private readonly FogOfWarRecorder _intelligence = new();
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly UprisingResolver _resolver;
        private readonly CaptiveCommands _captives;
        private readonly PlanetaryControlCommands _planetaryControl;

        /// <summary>
        /// Reveals incident intelligence and applies the rolled consequences in order.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        /// <param name="resolver">Rolls the incident outcome.</param>
        /// <param name="jedi">Applies Force growth after evasion.</param>
        /// <param name="captives">Releases captured officers.</param>
        /// <param name="planetaryControl">Applies support and ownership changes.</param>
        public UprisingIncidents(
            GameRoot game,
            IRandomNumberProvider provider,
            UprisingResolver resolver,
            JediCommands jedi,
            CaptiveCommands captives,
            PlanetaryControlCommands planetaryControl
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            _captives = captives ?? throw new ArgumentNullException(nameof(captives));
            _planetaryControl =
                planetaryControl ?? throw new ArgumentNullException(nameof(planetaryControl));
            _duelResolver = new DuelResolver(
                game,
                provider,
                jedi ?? throw new ArgumentNullException(nameof(jedi))
            );
        }

        /// <summary>
        /// Resolves one uprising incident and applies its consequences.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">The result collection receiving incident effects.</param>
        internal void ApplyIncident(Planet planet, Faction faction, List<GameResult> results)
        {
            RevealIncidentIntelligence(planet, faction, results);
            (int uprisingEffect, int uprisingSeverity) = _resolver.ResolveIncident(planet, faction);
            ApplyUprisingConsequence(planet, faction.InstanceID, uprisingEffect, results);
            ApplyUprisingConsequence(planet, faction.InstanceID, uprisingSeverity, results);

            if (_resolver.HasActiveInciteMission(planet))
            {
                PlanetSupportChangedResult shift = _planetaryControl.ApplyPopularSupportChange(
                    planet,
                    faction,
                    _game.Config.Uprising.InciteMissionSupportShift
                );
                if (shift != null)
                    results.Add(shift);
            }
        }

        /// <summary>
        /// Records the information supplied by informants before incident consequences change it.
        /// </summary>
        /// <param name="planet">The planet supplying the information.</param>
        /// <param name="controller">The faction controlling the planet before the incident.</param>
        /// <param name="results">The collection receiving the incident report.</param>
        private void RevealIncidentIntelligence(
            Planet planet,
            Faction controller,
            List<GameResult> results
        )
        {
            List<PlanetIntelligenceCategory> categories = _game
                .Config
                .Uprising
                .IncidentIntelligence;
            if (categories.Count == 0)
                return;
            Faction recipient = _game
                .GetFactions()
                .FirstOrDefault(faction => faction != controller);
            PlanetSector sector = planet.GetParentOfType<PlanetSector>();
            if (recipient == null || sector == null)
                return;

            PlanetIntelligenceCategory category = categories[
                _provider.NextInt(0, categories.Count)
            ];
            _intelligence.RecordIntelligenceSnapshot(
                recipient,
                planet,
                sector,
                _game.CurrentTick,
                category,
                includeDescendants: false
            );
            results.Add(
                new PlanetUprisingIncidentResult
                {
                    Planet = planet,
                    Faction = controller,
                    Recipient = recipient,
                    Intelligence = category,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Dispatches an uprising consequence to its handler based on the table result code.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="consequence">The consequence code from the uprising table.</param>
        /// <param name="results">Result list to append events to.</param>
        private void ApplyUprisingConsequence(
            Planet planet,
            string controllerInstanceId,
            int consequence,
            List<GameResult> results
        )
        {
            switch (consequence)
            {
                case 1:
                    DestroyRandomBuilding(planet, controllerInstanceId, results);
                    return;
                case 2:
                    DestroyRandomRegiment(planet, controllerInstanceId, results);
                    return;
                case 3:
                    InjureRandomOfficer(planet, controllerInstanceId, results);
                    return;
                case 4:
                    FreeRandomCapturedOfficer(planet, controllerInstanceId, results);
                    return;
                case 5:
                    FreeAllCapturedOfficers(planet, controllerInstanceId, results);
                    return;
            }
        }

        /// <summary>
        /// Destroys a random controller-owned building on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void DestroyRandomBuilding(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Building> facilities = planet
                .GetAllBuildings()
                .Where(b =>
                    b.GetOwnerInstanceID() == controllerInstanceId && b.IsAtAssignedContainer()
                )
                .ToList();

            DestroyRandomUprisingTarget(facilities, planet, results);
        }

        /// <summary>
        /// Destroys a random controller-owned regiment on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void DestroyRandomRegiment(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Regiment> regiments = planet
                .GetAllRegiments()
                .Where(r =>
                    r.GetOwnerInstanceID() == controllerInstanceId && r.IsAtAssignedContainer()
                )
                .ToList();

            if (DestroyRandomUprisingTarget(regiments, planet, results))
            {
                results.Add(
                    new PlanetGarrisonChangedResult { Planet = planet, Tick = _game.CurrentTick }
                );
            }
        }

        /// <summary>
        /// Destroys a random uprising target and records its destruction.
        /// </summary>
        /// <typeparam name="T">Type of scene node that can be destroyed.</typeparam>
        /// <param name="candidates">Possible incident targets.</param>
        /// <param name="planet">Planet where the incident occurs.</param>
        /// <param name="results">Result list to append events to.</param>
        /// <returns>True when a target was destroyed.</returns>
        private bool DestroyRandomUprisingTarget<T>(
            List<T> candidates,
            Planet planet,
            List<GameResult> results
        )
            where T : class, ISceneNode
        {
            if (candidates.Count == 0)
                return false;

            ISceneNode destroyed = candidates[_provider.NextInt(0, candidates.Count)];
            _game.DeleteNode(destroyed);
            results.Add(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = destroyed,
                    Context = planet,
                    Tick = _game.CurrentTick,
                }
            );
            return true;
        }

        /// <summary>
        /// Rolls combat-based injury for a random uncaptured controller-owned officer.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void InjureRandomOfficer(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Officer> candidates = GetIncidentOfficers(
                planet,
                controllerInstanceId,
                isCaptured: false
            );
            if (candidates.Count == 0)
                return;

            Officer target = candidates[_provider.NextInt(0, candidates.Count)];
            results.AddRange(_duelResolver.InjureOfficer(target));
        }

        /// <summary>
        /// Frees one randomly selected officer held captive by the controller on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void FreeRandomCapturedOfficer(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Officer> candidates = GetIncidentOfficers(
                planet,
                controllerInstanceId,
                isCaptured: true
            );
            if (candidates.Count == 0)
                return;

            Officer target = candidates[_provider.NextInt(0, candidates.Count)];
            FreeOfficer(target, planet, results);
        }

        /// <summary>
        /// Frees all officers held captive by the controller on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void FreeAllCapturedOfficers(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Officer> captured = GetIncidentOfficers(
                planet,
                controllerInstanceId,
                isCaptured: true
            );
            foreach (Officer target in captured)
                FreeOfficer(target, planet, results);
        }

        /// <summary>
        /// Gets stationary, living officers on the surface or a local mission.
        /// Free officers must serve the controller; captives must be held by the controller.
        /// </summary>
        /// <param name="planet">The planet whose officers are inspected.</param>
        /// <param name="controllerInstanceId">The controlling faction identifier.</param>
        /// <param name="isCaptured">The required capture state.</param>
        /// <returns>The officers eligible for an uprising incident.</returns>
        private static List<Officer> GetIncidentOfficers(
            Planet planet,
            string controllerInstanceId,
            bool isCaptured
        )
        {
            return planet
                .GetAllOfficers()
                .Concat(
                    planet
                        .GetChildren<Mission>()
                        .SelectMany(mission =>
                            mission
                                .GetMainParticipants(includeDisabled: true)
                                .Concat(mission.GetDecoyParticipants(includeDisabled: true))
                        )
                        .OfType<Officer>()
                )
                .Where(officer =>
                    (isCaptured ? officer.CaptorInstanceID : officer.GetOwnerInstanceID())
                        == controllerInstanceId
                    && officer.Movement == null
                    && !officer.IsKilled
                    && officer.IsCaptured == isCaptured
                    && (!isCaptured || officer.IsActive())
                )
                .ToList();
        }

        /// <summary>
        /// Sends a captive to safety and records the release after movement is accepted.
        /// </summary>
        /// <param name="officer">The officer whose state changes.</param>
        /// <param name="planet">The planet where the incident occurs.</param>
        /// <param name="results">The result collection receiving the state change.</param>
        private void FreeOfficer(Officer officer, Planet planet, List<GameResult> results)
        {
            OfficerCaptureStateResult release = _captives.TryReleaseToSafety(officer, planet);
            if (release != null)
                results.Add(release);
        }
    }
}
