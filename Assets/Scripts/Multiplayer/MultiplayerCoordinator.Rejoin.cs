using System;
using System.IO;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Gameplay;
using Rebellion.Util.Logging;
using UnityEngine;

namespace Rebellion.Multiplayer
{
    /// <summary>
    /// Retains a paused campaign and restores its authenticated participants after connection loss.
    /// </summary>
    public sealed partial class MultiplayerCoordinator
    {
        private string _admittedGuestUserID;
        private MultiplayerPacket _pendingRejoinPacket;
        private bool _waitingForRejoin;
        private bool _checkpointPending;
        private bool _recoveryPausePending;
        private bool _recoveryOfferSent;
        private bool _returningToRecovery;
        private bool _publishedRecoveryOwner;
        private Task _recoveryPublication = Task.CompletedTask;
        private MultiplayerRecoveryRecord _recoveryRecord;
        private MultiplayerSnapshot _recoverySnapshot;
        private Exception _recoveryRejection;

        /// <summary>
        /// Gets whether this authenticated account has a durable multiplayer continuation to reopen.
        /// </summary>
        public bool HasRecovery => _recoveryRecord != null && _launchConfiguration == null;

        /// <summary>
        /// Gets the authenticated account's saved role before opening its recovery connection.
        /// </summary>
        public MultiplayerRole RecoveryRole =>
            HasRecovery && _backend != null
                ? _recoveryRecord.GetRole(_backend.LocalUserID)
                : MultiplayerRole.None;

        /// <summary>
        /// Gets whether scene startup is reopening an existing paused multiplayer campaign.
        /// </summary>
        public bool IsRejoining => _returningToRecovery || _waitingForRejoin;

        /// <summary>
        /// Opens the authenticated account's protected checkpoint store.
        /// </summary>
        /// <returns>The recovery store in the selected application save directory.</returns>
        private MultiplayerRecoveryStore GetRecoveryStore() =>
            new MultiplayerRecoveryStore(_saveGames.GetSaveDirectoryPath());

        /// <summary>
        /// Requests one continuation after an existing shared save or load completes.
        /// </summary>
        private void RequestRecoveryCheckpoint()
        {
            _checkpointPending = true;
        }

        /// <summary>
        /// Reads the small campaign reservation after authentication without decoding its world.
        /// </summary>
        private void RefreshRecoveryRecord()
        {
            if (_backend == null || _launchConfiguration != null)
                return;
            try
            {
                _recoveryRecord = GetRecoveryStore().ReadRecord(_backend.LocalUserID);
            }
            catch (Exception exception)
            {
                _recoveryRecord = null;
                GameLogger.Warning("Could not read multiplayer recovery: " + exception.Message);
            }
        }

        /// <summary>
        /// Checks local recovery for an already signed-in account without opening the server browser.
        /// </summary>
        /// <returns>The pending authenticated recovery lookup.</returns>
        public async Task CheckForRecoveryAsync()
        {
            RequireInitialized();
            var cancellationToken = _sessionCancellation.Token;
            try
            {
                _recoveryRecord = null;
                if (PlayerSession == null || !GetRecoveryStore().HasCheckpoints)
                    return;
                EpicMultiplayerBackend backend = await _onlineClient.ConnectAsync();
                cancellationToken.ThrowIfCancellationRequested();
                _backend = backend;
                RefreshRecoveryRecord();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (!cancellationToken.IsCancellationRequested)
                    Debug.LogWarning("Could not check multiplayer recovery: " + exception.Message);
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                    StateChanged?.Invoke();
            }
        }

        /// <summary>
        /// Removes the authenticated account's declined recovery without changing its manual saves.
        /// </summary>
        public void DiscardRecovery()
        {
            if (!HasRecovery || _backend == null)
                return;
            GetRecoveryStore().Delete(_backend.LocalUserID, _recoveryRecord.campaignID);
            _recoveryRecord = null;
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Connects the saved participants directly and lets the host reopen its durable checkpoint.
        /// </summary>
        /// <param name="selected">An optional browser selection identifying the retained campaign.</param>
        /// <returns>The pending authenticated connection and recovery launch.</returns>
        public async Task ResumeAsync(MultiplayerGameListing selected = null)
        {
            MultiplayerRecoveryRecord record = _recoveryRecord;
            if (record == null)
                throw new InvalidOperationException("There is no multiplayer recovery checkpoint.");
            if (selected != null)
                record.ValidateListing(selected);
            var cancellationToken = BeginSession(MultiplayerRole.Guest);
            _recoveryRecord = record;
            _returningToRecovery = true;
            SetStatus(GameText.Label("Reconnecting to your previous game..."));
            try
            {
                await _leaveTask;
                cancellationToken.ThrowIfCancellationRequested();
                _backend = await _onlineClient.ConnectAsync();
                cancellationToken.ThrowIfCancellationRequested();
                _role = record.GetRole(_backend.LocalUserID);
                _playerName = NormalizePlayerName(_onlineClient.Session.DisplayName);
                _gameName = record.gameName;
                _hostPlayerName = record.hostName;
                _expectedFingerprint = record.contentFingerprint;
                _waitingForRejoin = true;
                _admittedGuestUserID = record.guestUserID;
                SetStatus(CreateRejoinNotice());
                if (_role != MultiplayerRole.Host)
                {
                    _peer = OpenRecoveryPeer();
                    return;
                }
                GameRoot state;
                try
                {
                    state = GetRecoveryStore().ReadState(_backend.LocalUserID);
                    record.ValidateState(state);
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        "Your saved game could not be loaded. Try loading a manual save.",
                        exception
                    );
                }
                _hostSummary = state.Summary;
                ContentPack active = _getActiveContent();
                UserContentSettings preferences = _getContentSettings?.Invoke();
                _lobbyContent = await Task.Run(() =>
                    SaveContentResolver.Open(active, _hostSummary, preferences)
                );
                cancellationToken.ThrowIfCancellationRequested();
                _contentIdentity.GetFor(_lobbyContent);
                _recoveryPausePending = true;
                _checkpointPending = true;
                BeginInitialization(Guid.NewGuid().ToString("N"));
                _peer = OpenRecoveryPeer();
                LaunchRecovery(state);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;
                FailRecovery(exception);
            }
        }

        /// <summary>
        /// Ends a failed reconnection while retaining its checkpoint for another attempt.
        /// </summary>
        /// <param name="exception">The connection or saved-state failure to present.</param>
        private void FailRecovery(Exception exception)
        {
            if (_recoveryRejection != null)
                return;
            GameLogger.LogException(exception);
            if (_peer?.IsConnected != true)
            {
                FinishRecoveryFailure(exception);
                return;
            }

            _sessionManager?.BlockGameOperations();
            _sessionManager?.GetActiveGameManager()?.ApplyGameSpeed(TickSpeed.Paused);
            ResetRecovery();
            _recoveryRejection = exception;
            Failure = exception;
            QueueSend(
                new MultiplayerPacket(
                    MultiplayerMessageType.Welcome,
                    JsonUtility.ToJson(
                        new MultiplayerWelcomeMessage
                        {
                            accepted = false,
                            error = exception.Message,
                        }
                    )
                )
            );
            SetStatus(GameText.Label("Could not reconnect to your previous game."));
        }

        /// <summary>
        /// Releases a rejected connection after acknowledgment while retaining its checkpoint.
        /// </summary>
        /// <param name="exception">The failure already presented to the returning player.</param>
        private void FinishRecoveryFailure(Exception exception)
        {
            MultiplayerRecoveryRecord record = _recoveryRecord;
            Disconnect();
            _recoveryRecord = record;
            Failure = exception;
            SetStatus(GameText.Label("Could not reconnect to your previous game."));
        }

        /// <summary>
        /// Blocks new orders while an executing tick finishes or returns to the last completed checkpoint.
        /// </summary>
        private void EndForPeerDeparture()
        {
            GameRoot currentGame = _sessionManager?.GetActiveGame();
            if (
                currentGame == null
                || _isContentTransitionInProgress()
                || IsTransferringScene
                || _turnProtocol?.HasDeclaredVictory == true
                || _recoverySnapshot == null
                || _recoveryRecord?.campaignID != currentGame.Metadata?.CampaignID
            )
            {
                bool interruptedLaunch = _isContentTransitionInProgress();
                _sessionManager?.BlockGameOperations();
                _sessionManager?.GetActiveGameManager()?.ApplyGameSpeed(TickSpeed.Paused);
                SessionEndNotice.ShowOpponentDeparture();
                Disconnect();
                if (interruptedLaunch)
                    _recoverInterruptedLoad(null);
                return;
            }
            _synchronizationReady = false;
            _waitingForRejoin = true;
            _recoveryOfferSent = false;
            _publishedRecoveryOwner = false;
            _recoveryPausePending = true;
            _checkpointPending = true;
            _pendingRejoinPacket = null;
            _rejectingGuest = false;
            _pendingInitialSnapshot = null;
            _snapshotAdmission.Clear();
            _remoteReady = false;
            _sessionManager.BlockGameOperations();
            ReleaseGameplay();
            _readyPresentationSession = _sessionManager.GetActiveGameSession();
            PrepareDisconnectedSaves();
            _sessionManager.GetActiveGameManager().BindSpeedRequests(RequestGameSpeed);
            _peer = OpenRecoveryPeer();
            SetStatus(CreateRejoinNotice());
        }

        /// <summary>
        /// Admits the saved counterpart without lobby membership, with only the guest initiating.
        /// </summary>
        /// <returns>The campaign-scoped authenticated connection.</returns>
        private IMultiplayerPeer OpenRecoveryPeer()
        {
            MultiplayerRecoveryRecord record =
                _recoveryRecord
                ?? throw new InvalidOperationException("No campaign recovery record is available.");
            string counterpart =
                _role == MultiplayerRole.Host ? record.guestUserID : record.hostUserID;
            record.ValidatePeer(_backend.LocalUserID, counterpart);
            return _backend.OpenRecoveryPeer(
                record.campaignID,
                counterpart,
                _role == MultiplayerRole.Guest
            );
        }

        /// <summary>
        /// Gives the surviving session local save ownership without admitting independent loads or orders.
        /// </summary>
        private void PrepareDisconnectedSaves()
        {
            var runtime = _sessionManager;
            GameSession session = runtime.GetActiveGameSession();
            _localSaves = new MultiplayerDisconnectedSaves(
                runtime,
                _role,
                () =>
                {
                    if (
                        !_disposed
                        && _waitingForRejoin
                        && ReferenceEquals(_sessionManager, runtime)
                        && ReferenceEquals(runtime.GetActiveGameSession(), session)
                    )
                        RequestRecoveryCheckpoint();
                }
            );
        }

        /// <summary>
        /// Describes the reserved counterpart without exposing transport implementation details.
        /// </summary>
        /// <returns>The compact galaxy-area connection notice.</returns>
        private string CreateRejoinNotice() =>
            GameText.Label("Waiting for ")
            + (_role == MultiplayerRole.Host ? _recoveryRecord?.guestName : _hostPlayerName)
            + GameText.Label(" to reconnect...");

        /// <summary>
        /// Captures only requested lifecycle checkpoints at a writable simulation boundary.
        /// </summary>
        private void ProcessRejoinRecovery()
        {
            GameSession session = _sessionManager?.GetActiveGameSession();
            if (
                session == null
                || !ReferenceEquals(_readyPresentationSession, session)
                || _turnProtocol?.HasDeclaredVictory == true
            )
                return;
            if (_recoveryPausePending)
            {
                if (!session.CanExecuteCommands)
                    return;
                if (!session.CanCaptureSettledState)
                {
                    try
                    {
                        RestoreCompletedRecoveryCheckpoint();
                    }
                    catch (Exception exception)
                    {
                        _recoveryPausePending = false;
                        HandleGameplayFailure(exception);
                        return;
                    }
                }
                _recoveryPausePending = false;
                _sessionManager.GetActiveGameManager().ApplyGameSpeed(TickSpeed.Paused);
                foreach (Player player in session.Game.GetPlayers())
                {
                    if (player.ControllerType != PlayerControllerType.Human)
                        continue;
                    player.RequestedGameSpeed = TickSpeed.Paused;
                    player.GameSpeedSelectionRevision = checked(
                        player.GameSpeedSelectionRevision + 1
                    );
                }
                _sessionManager.ResumeMultiplayerOperations();
                if (ReferenceEquals(_readyPresentationSession, session))
                    _sessionManager.NotifyGameStateChanged();
            }
            if (!session.CanCaptureSettledState)
                return;
            if (_waitingForRejoin && _backend.IsLobbyOwner && !_publishedRecoveryOwner)
            {
                _publishedRecoveryOwner = true;
                _listingState = "rejoining";
                _ = UpdateHostedListingAsync(_sessionCancellation.Token);
            }
            if (_checkpointPending && _recoveryPublication.IsCompleted)
            {
                _checkpointPending = false;
                try
                {
                    MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(session);
                    MultiplayerRecoveryRecord record = CreateRecoveryRecord(snapshot.Hash);
                    _recoverySnapshot = snapshot;
                    _recoveryRecord = record;
                    _recoveryPublication = PublishRecoveryAsync(
                        _backend.LocalUserID,
                        _recoveryRecord,
                        _recoverySnapshot
                    );
                }
                catch (Exception exception)
                {
                    HandleGameplayFailure(exception);
                    SetStatus(
                        GameText.Label("The recovery checkpoint could not be prepared: ")
                            + exception.Message
                    );
                    return;
                }
            }
            if (_waitingForRejoin && _pendingRejoinPacket != null && _peer?.IsConnected == true)
            {
                MultiplayerPacket packet = _pendingRejoinPacket;
                _pendingRejoinPacket = null;
                HandlePacket(packet);
            }
        }

        /// <summary>
        /// Discards an interrupted turn and restores the retained completed world before negotiating rejoin.
        /// </summary>
        private void RestoreCompletedRecoveryCheckpoint()
        {
            MultiplayerSnapshot snapshot =
                _recoverySnapshot
                ?? throw new InvalidOperationException(
                    "No completed recovery checkpoint is available."
                );
            GameRoot state = MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash);
            _recoveryRecord.ValidateState(state);
            ConfigureGame(state);
            ReplaceGame(state);
        }

        /// <summary>
        /// Publishes owned checkpoint bytes without letting a departed connection cancel durable storage.
        /// </summary>
        /// <param name="userID">The authenticated local account captured before publication.</param>
        /// <param name="record">The immutable participant and checkpoint metadata.</param>
        /// <param name="snapshot">The captured continuation bytes.</param>
        /// <returns>The observed durable publication.</returns>
        private async Task PublishRecoveryAsync(
            string userID,
            MultiplayerRecoveryRecord record,
            MultiplayerSnapshot snapshot
        )
        {
            try
            {
                await GetRecoveryStore().WriteAsync(userID, record, snapshot);
            }
            catch (Exception exception)
            {
                GameLogger.LogException(exception);
                if (!_disposed && ReferenceEquals(_recoveryRecord, record))
                    SetStatus(
                        GameText.Label("The recovery checkpoint could not be saved: ")
                            + exception.Message
                    );
            }
        }

        /// <summary>
        /// Records original participant roles independently of room ownership migration.
        /// </summary>
        /// <param name="hash">The exact captured continuation hash.</param>
        /// <returns>The account-bound checkpoint identity and content contract.</returns>
        private MultiplayerRecoveryRecord CreateRecoveryRecord(string hash)
        {
            GameRoot game = _sessionManager.GetActiveGame();
            MultiplayerCampaignIdentity identity = game.Metadata.MultiplayerCampaign;
            return new MultiplayerRecoveryRecord
            {
                campaignID = game.Metadata.CampaignID,
                gameName = _gameName,
                hostName = game.GetFactionPlayer(identity.HostFactionID).DisplayName,
                guestName = game.GetFactionPlayer(identity.GuestFactionID).DisplayName,
                hostUserID = identity.HostUserID,
                guestUserID = identity.GuestUserID,
                hostFactionID = identity.HostFactionID,
                guestFactionID = identity.GuestFactionID,
                contentFingerprint = EpicLobbyListing.HashContent(
                    CreateContentFingerprint(game.Summary)
                ),
                snapshotHash = hash,
            };
        }

        /// <summary>
        /// Admits only the reserved counterpart and offers the survivor's settled continuation.
        /// </summary>
        /// <param name="packet">The returning participant's handshake.</param>
        private void HandleRecoveryHello(MultiplayerPacket packet)
        {
            if (!_waitingForRejoin || _recoveryOfferSent)
                return;
            MultiplayerHelloMessage hello = JsonUtility.FromJson<MultiplayerHelloMessage>(
                packet.Metadata
            );
            try
            {
                if (
                    hello?.protocolVersion != _protocolVersion
                    || hello.recoveryCampaignID != _recoveryRecord?.campaignID
                )
                    throw new InvalidDataException(
                        "This campaign is reserved for its returning player."
                    );
                _recoveryRecord.ValidatePeer(_backend.LocalUserID, _backend.RemoteUserID);
                MultiplayerCompatibility.ValidateBuild(hello.simulationBuild);
                if (hello.contentFingerprint != _recoveryRecord.contentFingerprint)
                    throw new InvalidDataException(
                        "The returning player's content selection does not match."
                    );
                if (
                    !_recoveryRecord.ShouldOfferState(
                        _backend.LocalUserID,
                        _returningToRecovery,
                        hello.returningToRecovery
                    )
                )
                {
                    SendHello();
                    return;
                }
                if (
                    _sessionManager?.GetActiveGameSession()?.CanCaptureSettledState != true
                    || !ReferenceEquals(
                        _readyPresentationSession,
                        _sessionManager.GetActiveGameSession()
                    )
                    || _recoveryPausePending
                    || _checkpointPending
                )
                {
                    _pendingRejoinPacket = packet;
                    return;
                }
                _recoveryRecord.UpdatePlayerNames(
                    _backend.LocalUserID,
                    _playerName,
                    NormalizePlayerName(hello.playerName)
                );
                _hostPlayerName = _recoveryRecord.hostName;
                _lobby?.UpdateDisplayNames(_recoveryRecord.hostName, _recoveryRecord.guestName);
                BeginInitialization(Guid.NewGuid().ToString("N"));
                MultiplayerSnapshot snapshot = PrepareInitialState(
                    out MultiplayerSnapshotMessage metadata
                );
                _recoveryRecord = CreateRecoveryRecord(snapshot.Hash);
                _recoveryOfferSent = true;
                _rejectingGuest = false;
                QueueSend(
                    new MultiplayerPacket(
                        MultiplayerMessageType.RecoveryWelcome,
                        JsonUtility.ToJson(
                            new MultiplayerRecoveryOffer
                            {
                                record = _recoveryRecord,
                                snapshot = metadata,
                                simulationBuild = MultiplayerCompatibility.SimulationBuild,
                                gameplayContent = _contentIdentity.GetFor(_lobbyContent),
                            }
                        ),
                        snapshot.Payload
                    )
                );
                SetStatus(GameText.Label("The returning player is loading the paused game"));
            }
            catch (Exception exception)
            {
                QueueSend(
                    new MultiplayerPacket(
                        MultiplayerMessageType.Welcome,
                        JsonUtility.ToJson(
                            new MultiplayerWelcomeMessage
                            {
                                accepted = false,
                                error = exception.Message,
                            }
                        )
                    )
                );
                _rejectingGuest = true;
            }
        }

        /// <summary>
        /// Verifies the authenticated survivor before decoding or launching its campaign state.
        /// </summary>
        /// <param name="packet">The survivor's complete recovery offer.</param>
        private void HandleRecoveryWelcome(MultiplayerPacket packet)
        {
            bool livePeer = _waitingForRejoin && !_recoveryOfferSent && _sessionManager != null;
            if ((!_returningToRecovery && !livePeer) || _recoveryRecord == null)
                throw new InvalidOperationException("No campaign recovery is being negotiated.");
            if (
                _launchConfiguration != null
                && (
                    _sessionManager?.GetActiveGameSession()?.CanExecuteCommands != true
                    || !ReferenceEquals(
                        _readyPresentationSession,
                        _sessionManager.GetActiveGameSession()
                    )
                )
            )
            {
                _pendingRejoinPacket = packet;
                return;
            }
            MultiplayerRecoveryOffer offer = JsonUtility.FromJson<MultiplayerRecoveryOffer>(
                packet.Metadata
            );
            _recoveryRecord.ValidateOffer(offer?.record);
            _recoveryRecord.ValidatePeer(_backend.LocalUserID, _backend.RemoteUserID);
            MultiplayerCompatibility.ValidateBuild(offer.simulationBuild);
            if (livePeer)
                MultiplayerCompatibility.ValidateContent(
                    _contentIdentity.GetFor(_lobbyContent),
                    offer.gameplayContent
                );
            if (
                offer.snapshot == null
                || offer.snapshot.hash != offer.record.snapshotHash
                || !Guid.TryParseExact(offer.snapshot.initializationID, "N", out _)
            )
                throw new InvalidDataException("The recovery has no initialization identity.");
            GameRoot state = MultiplayerSnapshotCodec.Restore(
                packet.Payload,
                offer.record.snapshotHash
            );
            offer.record.ValidateState(state);
            _recoveryRecord = offer.record;
            _gameName = offer.record.gameName;
            _role = offer.record.GetRole(_backend.LocalUserID);
            _hostPlayerName = offer.record.hostName;
            _lobby?.UpdateDisplayNames(offer.record.hostName, offer.record.guestName);
            _admittedGuestUserID = offer.record.guestUserID;
            BeginInitialization(offer.snapshot.initializationID);
            _pendingRejoinSnapshot = offer.snapshot;
            if (livePeer)
            {
                ConfigureGame(state);
                ReplaceGame(state);
                _sessionManager.GetActiveGameManager().BindSpeedRequests(RequestGameSpeed);
                _recoveryPausePending = false;
                _checkpointPending = false;
                _recoveryOfferSent = true;
                SetStatus(GameText.Label("Synchronizing the game"));
                NotifyPresentationReady(_sessionManager);
                return;
            }
            PrepareRecoveryContent(state, offer.gameplayContent);
        }

        /// <summary>
        /// Resolves the exact installed content before restoring the offered continuation.
        /// </summary>
        /// <param name="state">The authenticated independently decoded runtime state.</param>
        /// <param name="gameplayContent">The sending player's current gameplay-data fingerprint.</param>
        private async void PrepareRecoveryContent(GameRoot state, string gameplayContent)
        {
            var cancellationToken = _sessionCancellation.Token;
            IMultiplayerPeer receivingPeer = _peer;
            try
            {
                ContentPack active = _getActiveContent();
                UserContentSettings preferences = _getContentSettings?.Invoke();
                ContentPack content = await Task.Run(() =>
                    SaveContentResolver.Open(active, state.Summary, preferences)
                );
                cancellationToken.ThrowIfCancellationRequested();
                if (!ReferenceEquals(receivingPeer, _peer))
                    return;
                MultiplayerCompatibility.ValidateContent(
                    _contentIdentity.GetFor(content),
                    gameplayContent
                );
                _lobbyContent = content;
                LaunchRecovery(state);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (
                    cancellationToken.IsCancellationRequested
                    || !ReferenceEquals(receivingPeer, _peer)
                )
                    return;
                FailRecovery(exception);
            }
        }

        /// <summary>
        /// Restores each account to its original faction and hands the continuation to scene composition.
        /// </summary>
        /// <param name="state">The verified saved or survivor-supplied continuation.</param>
        private void LaunchRecovery(GameRoot state)
        {
            state.SetGameSpeed(TickSpeed.Paused);
            foreach (Player player in state.GetPlayers())
                if (player.ControllerType == PlayerControllerType.Human)
                    player.RequestedGameSpeed = TickSpeed.Paused;
            _hostSummary = state.Summary;
            _launchConfiguration = new MultiplayerLaunchConfiguration(
                _hostSummary,
                _role == MultiplayerRole.Host
                    ? _recoveryRecord.hostFactionID
                    : _recoveryRecord.guestFactionID,
                _recoveryRecord.hostFactionID,
                _recoveryRecord.guestFactionID,
                state
            );
            SetStatus(GameText.Label("Rejoining the paused game"));
            LaunchGame(_lobbyContent, _launchConfiguration);
        }

        /// <summary>
        /// Releases connection-scoped recovery work while retaining the durable campaign reservation.
        /// </summary>
        private void ResetRecovery()
        {
            _admittedGuestUserID = null;
            _pendingRejoinPacket = null;
            _waitingForRejoin = _checkpointPending = _recoveryPausePending = false;
            _recoveryOfferSent = _returningToRecovery = _publishedRecoveryOwner = false;
            _recoverySnapshot = null;
            _recoveryRejection = null;
            _pendingRejoinSnapshot = null;
        }
    }

    /// <summary>
    /// Offers a paused continuation together with the sender's current compatibility information.
    /// </summary>
    [Serializable]
    internal sealed class MultiplayerRecoveryOffer
    {
        public MultiplayerRecoveryRecord record;
        public MultiplayerSnapshotMessage snapshot;
        public string simulationBuild;
        public string gameplayContent;
    }
}
