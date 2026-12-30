using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Groups movement arrivals and completed routes into faction reports.
    /// </summary>
    internal sealed class ArrivalMessages
    {
        private readonly MessageComposer _composer;
        private readonly DeploymentMessages _deployments;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        /// <param name="deployments">Builds deployment reports for arriving facilities.</param>
        internal ArrivalMessages(MessageComposer composer, DeploymentMessages deployments)
        {
            _composer = composer;
            _deployments = deployments;
        }

        /// <summary>
        /// Adds arrival messages.
        /// </summary>
        /// <param name="arrivals">The arrivals.</param>
        /// <param name="deployments">The deployments.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddArrivalMessages(
            IEnumerable<UnitArrivedResult> arrivals,
            IEnumerable<GameObjectDeployedResult> deployments,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            HashSet<string> deployedUnitIds = deployments
                .Where(deployment => deployment?.GameObject != null)
                .Select(deployment => deployment.GameObject.GetInstanceID())
                .ToHashSet();
            UnitArrivedResult[] arrivalResults = arrivals
                .Where(arrival =>
                    arrival?.Unit != null
                    && arrival.Destination != null
                    && arrival.Unit is not Officer { IsCaptured: true }
                    && (arrival.Unit as ISceneNode)?.GetParent() is not Mission
                    && !deployedUnitIds.Contains(arrival.Unit.GetInstanceID())
                )
                .ToArray();
            var shipGroups =
                new Dictionary<
                    (string Owner, string Destination, string Group),
                    List<CapitalShip>
                >();
            var shipDestinations =
                new Dictionary<(string Owner, string Destination, string Group), Planet>();
            var personnelGroups =
                new Dictionary<
                    (string Owner, string Destination, string Group),
                    List<IGameEntity>
                >();
            var personnelDestinations =
                new Dictionary<(string Owner, string Destination, string Group), Planet>();
            List<UnitArrivedResult> unitArrivals = new List<UnitArrivedResult>();

            HashSet<Fleet> reportedFleets = new HashSet<Fleet>();
            foreach (UnitArrivedResult arrival in arrivalResults)
            {
                Fleet fleet = arrival.ArrivedFleet ?? arrival.Unit as Fleet;
                if (fleet != null)
                {
                    if (!reportedFleets.Add(fleet))
                        continue;
                    Faction faction = GetArrivalFaction(game, fleet.GetOwnerInstanceID());
                    AddArrivalDelivery(
                        deliveries,
                        faction,
                        CreateFleet(faction, fleet, arrival.Destination)
                    );
                    continue;
                }
                if (arrival.Unit is CapitalShip ship)
                {
                    var key = Key(ship, arrival);
                    AddGroup(shipGroups, shipDestinations, key, ship, arrival.Destination);
                    continue;
                }
                if (arrival.Unit is Officer or SpecialForces)
                {
                    IGameEntity personnel = arrival.Unit;
                    var key = Key(personnel, arrival);
                    AddGroup(
                        personnelGroups,
                        personnelDestinations,
                        key,
                        personnel,
                        arrival.Destination
                    );
                    continue;
                }
                if (arrival.Unit is Regiment or Starfighter)
                {
                    unitArrivals.Add(arrival);
                    continue;
                }
                if (arrival.Unit is Building building)
                {
                    Faction faction = GetArrivalFaction(game, building.GetOwnerInstanceID());
                    MessageDelivery message =
                        building.BuildingType == BuildingType.Headquarters
                            ? CreateHeadquarters(faction, building, arrival.Destination)
                            : _deployments.CreateFacilityMessage(
                                faction,
                                building,
                                arrival.Destination
                            );
                    AddArrivalDelivery(deliveries, faction, message);
                }
            }

            foreach (var group in shipGroups)
            {
                Faction faction = GetArrivalFaction(game, group.Key.Owner);
                AddArrivalDelivery(
                    deliveries,
                    faction,
                    CreateShips(faction, group.Value, shipDestinations[group.Key])
                );
            }
            foreach (var group in personnelGroups)
            {
                Faction faction = GetArrivalFaction(game, group.Key.Owner);
                AddArrivalDelivery(
                    deliveries,
                    faction,
                    CreatePersonnel(faction, group.Value, personnelDestinations[group.Key], game)
                );
            }
            if (unitArrivals.Count == 0)
                return;

            MessageDefinition unitsDefinition = _composer.GetDefinition(
                MessageResultType.UnitsArrived
            );
            if (unitsDefinition == null)
                return;

            foreach (
                var group in unitArrivals.GroupBy(arrival =>
                    (
                        Arrival: Key(arrival.Unit, arrival),
                        Type: unitsDefinition.GetMessageType(
                            (arrival.Unit as ISceneNode)?.GetParent()
                        )
                    )
                )
            )
            {
                Faction faction = GetArrivalFaction(game, group.Key.Arrival.Owner);
                AddArrivalDelivery(
                    deliveries,
                    faction,
                    CreateUnits(
                        faction,
                        group.Select(arrival => arrival.Unit),
                        group.First().Destination,
                        unitsDefinition,
                        group.Key.Type
                    )
                );
            }
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="fleet">The fleet.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created fleet.</returns>
        private MessageDelivery CreateFleet(Faction faction, Fleet fleet, Planet destination)
        {
            MessageDelivery message = BuildArrivalMessage(
                MessageResultType.FleetArrived,
                faction,
                new Dictionary<string, string>
                {
                    { "fleet", fleet?.GetDisplayName() ?? string.Empty },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                }
            );
            SetArrivalLocation(message, destination, fleet);
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationType.FleetArrived
            );
        }

        /// <summary>
        /// Creates a delivery for each fleet that completed its assigned waypoint route.
        /// </summary>
        /// <param name="results">The completed fleet waypoint results.</param>
        /// <param name="game">The active game used to resolve receiving factions.</param>
        /// <param name="deliveries">The collection receiving prepared messages.</param>
        internal void AddFleetWaypointCompletionMessages(
            IEnumerable<FleetWaypointsCompletedResult> results,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (FleetWaypointsCompletedResult result in results)
            {
                if (result?.Fleet == null)
                    continue;

                Faction faction = GetArrivalFaction(game, result.Fleet.GetOwnerInstanceID());
                MessageDelivery message = BuildArrivalMessage(
                    MessageResultType.FleetWaypointsCompleted,
                    faction,
                    new Dictionary<string, string>
                    {
                        { "fleet", result.Fleet.GetDisplayName() ?? string.Empty },
                    }
                );
                SetArrivalLocation(message, result.Destination, result.Fleet);
                AddArrivalDelivery(deliveries, faction, message);
            }
        }

        /// <summary>
        /// Creates ships.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="ships">The ships.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created ships.</returns>
        private MessageDelivery CreateShips(
            Faction faction,
            IEnumerable<CapitalShip> ships,
            Planet destination
        )
        {
            CapitalShip[] array =
                ships?.Where(ship => ship != null).ToArray() ?? Array.Empty<CapitalShip>();
            MessageDelivery message = BuildArrivalMessage(
                MessageResultType.ShipsArrived,
                faction,
                new Dictionary<string, string>
                {
                    { "ships", string.Join("\n", array.Select(ship => ship.GetDisplayName())) },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                }
            );
            SetArrivalLocation(message, destination, array.FirstOrDefault());
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationType.UnitsArrived
            );
        }

        /// <summary>
        /// Creates units.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="units">The units.</param>
        /// <param name="destination">The destination.</param>
        /// <param name="definition">The arrival message definition.</param>
        /// <param name="messageType">The category shared by the arriving units.</param>
        /// <returns>The created units.</returns>
        private MessageDelivery CreateUnits(
            Faction faction,
            IEnumerable<IGameEntity> units,
            Planet destination,
            MessageDefinition definition,
            MessageType messageType
        )
        {
            IGameEntity[] array = units?.Where(unit => unit != null).ToArray();
            if (array == null || array.Length == 0)
                return null;
            MessageDelivery message = BuildArrivalMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "units", string.Join("\n", array.Select(unit => unit.GetDisplayName())) },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                messageType: messageType
            );
            SetArrivalLocation(message, destination, array[0] as ISceneNode);
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationType.UnitsArrived
            );
        }

        /// <summary>
        /// Creates personnel.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="personnel">The personnel.</param>
        /// <param name="destination">The destination.</param>
        /// <param name="game">The game.</param>
        /// <returns>The created personnel.</returns>
        private MessageDelivery CreatePersonnel(
            Faction faction,
            IEnumerable<IGameEntity> personnel,
            Planet destination,
            GameRoot game
        )
        {
            IGameEntity[] array =
                personnel?.Where(unit => unit != null).ToArray() ?? Array.Empty<IGameEntity>();
            if (array.Length == 0)
                return null;
            Officer reporter = array
                .OfType<Officer>()
                .FirstOrDefault(officer =>
                    officer.HasVoicePath(OfficerVoiceLineType.PersonnelArrived)
                );
            IGameEntity[] listed =
                reporter == null ? array : array.Where(unit => unit != reporter).ToArray();
            MessageResultType resultType =
                reporter == null ? MessageResultType.PersonnelArrived
                : listed.Length == 0 ? MessageResultType.PersonnelArrivedByOfficer
                : MessageResultType.PersonnelArrivedByOfficerWithCompany;
            MessageDelivery message = BuildArrivalMessage(
                resultType,
                faction,
                new Dictionary<string, string>
                {
                    { "officer", reporter?.GetDisplayName() ?? string.Empty },
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                    {
                        "personnel",
                        string.Join("\n", listed.Select(unit => unit.GetDisplayName()))
                    },
                },
                overlayImagePath: (reporter ?? array[0]).MessageImagePath,
                officerVoicePath: reporter?.GetVoicePath(
                    OfficerVoiceLineType.PersonnelArrived,
                    game.Random
                )
            );
            SetArrivalLocation(message, destination, reporter ?? array[0] as ISceneNode);
            return reporter == null
                ? MessageComposer.WithAdvisorNotification(
                    message,
                    AdvisorNotificationType.FieldPersonnel
                )
                : MessageComposer.WithAdvisorSubject(
                    message,
                    AdvisorSubjectNotification.Report,
                    reporter
                );
        }

        /// <summary>
        /// Creates headquarters.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="headquarters">The headquarters.</param>
        /// <param name="destination">The destination.</param>
        /// <returns>The created headquarters.</returns>
        private MessageDelivery CreateHeadquarters(
            Faction faction,
            Building headquarters,
            Planet destination
        )
        {
            MessageDefinition definition = _composer.GetDefinition(
                MessageResultType.HeadquartersArrived,
                factionInstanceId: faction?.InstanceID
            );
            MessageDelivery message = BuildArrivalMessage(
                definition,
                faction,
                new Dictionary<string, string>
                {
                    { "system", destination?.GetDisplayName() ?? string.Empty },
                },
                imageOverride: headquarters?.MessageImagePath
            );
            SetArrivalLocation(message, destination, headquarters);
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationType.UnitsArrived
            );
        }

        /// <summary>
        /// Builds arrival message.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="overlayImagePath">The overlay image path.</param>
        /// <param name="officerVoicePath">The officer voice path.</param>
        /// <returns>The constructed arrival message.</returns>
        private MessageDelivery BuildArrivalMessage(
            MessageResultType resultType,
            Faction faction,
            Dictionary<string, string> values,
            string overlayImagePath = null,
            string officerVoicePath = null
        ) =>
            BuildArrivalMessage(
                _composer.GetDefinition(resultType),
                faction,
                values,
                overlayImagePath: overlayImagePath,
                officerVoicePath: officerVoicePath
            );

        /// <summary>
        /// Builds arrival message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageOverride">The image override.</param>
        /// <param name="overlayImagePath">The overlay image path.</param>
        /// <param name="officerVoicePath">The officer voice path.</param>
        /// <param name="messageType">The category selected for this arrival, if specified.</param>
        /// <returns>The constructed arrival message.</returns>
        private MessageDelivery BuildArrivalMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            string imageOverride = null,
            string overlayImagePath = null,
            string officerVoicePath = null,
            MessageType? messageType = null
        )
        {
            MessageDelivery message = _composer.Templates.Build(
                definition,
                faction,
                values,
                imageOverride: imageOverride,
                overlayImagePath: definition?.ShowSubjectImage == true ? overlayImagePath : null,
                officerVoicePath: officerVoicePath,
                messageType: messageType
            );
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Builds the grouping key for one arriving unit.
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <param name="arrival">The arrival.</param>
        /// <returns>The unit owner, destination, and arrival group.</returns>
        private static (string Owner, string Destination, string Group) Key(
            IGameEntity unit,
            UnitArrivedResult arrival
        ) =>
            (
                (unit as ISceneNode)?.GetOwnerInstanceID(),
                arrival.Destination?.InstanceID,
                string.IsNullOrEmpty(arrival.MovementGroupID)
                    ? unit.InstanceID
                    : arrival.MovementGroupID
            );

        /// <summary>
        /// Adds group.
        /// </summary>
        /// <param name="groups">The groups.</param>
        /// <param name="destinations">The destinations.</param>
        /// <param name="key">The key.</param>
        /// <param name="item">The item.</param>
        /// <param name="destination">The destination.</param>
        /// <typeparam name="T">The delivered scene-node type grouped for the message.</typeparam>
        private static void AddGroup<T>(
            IDictionary<(string Owner, string Destination, string Group), List<T>> groups,
            IDictionary<(string Owner, string Destination, string Group), Planet> destinations,
            (string Owner, string Destination, string Group) key,
            T item,
            Planet destination
        )
        {
            if (!groups.TryGetValue(key, out List<T> items))
            {
                items = new List<T>();
                groups.Add(key, items);
                destinations.Add(key, destination);
            }
            items.Add(item);
        }

        /// <summary>
        /// Sets arrival location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetArrivalLocation(
            MessageDelivery message,
            Planet planet,
            ISceneNode target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = (target ?? planet)?.InstanceID;
        }

        /// <summary>
        /// Adds arrival delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="message">The message.</param>
        private void AddArrivalDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction faction,
            MessageDelivery message
        ) => MessageComposer.AddDelivery(deliveries, faction, message);

        /// <summary>
        /// Gets arrival faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="ownerID">The owner id.</param>
        /// <returns>The requested arrival faction.</returns>
        private static Faction GetArrivalFaction(GameRoot game, string ownerID) =>
            string.IsNullOrEmpty(ownerID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == ownerID);
    }
}
