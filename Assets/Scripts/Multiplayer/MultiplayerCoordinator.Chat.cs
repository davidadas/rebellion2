using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Rebellion.Multiplayer
{
    /// <summary>
    /// Owns the browser conversation separately from the two-player room transcript.
    /// </summary>
    public sealed partial class MultiplayerCoordinator
    {
        private readonly List<MultiplayerChatMessage> _generalChat = new();
        private EpicMultiplayerBackend _chatBackend;

        /// <summary>
        /// Raised for conversation received from the admitted game peer.
        /// </summary>
        public event Action<MultiplayerChatMessage> PeerChatReceived;

        /// <summary>
        /// Gets whether the admitted game peer is ready to receive chat.
        /// </summary>
        public bool CanSendPeerChat =>
            _synchronizationReady && _turnProtocol != null && _peer?.IsConnected == true;

        /// <summary>
        /// Gets the general conversation received by this signed-in client.
        /// </summary>
        public IReadOnlyList<MultiplayerChatMessage> GeneralChat => _generalChat;

        /// <summary>
        /// Gets whether general conversation can currently be sent.
        /// </summary>
        public bool IsGeneralChatConnected => _chatBackend?.IsGeneralChatConnected == true;

        /// <summary>
        /// Gets the current number of participants in the browser conversation.
        /// </summary>
        public int GeneralChatMemberCount => _chatBackend?.GeneralChatMemberCount ?? 0;

        /// <summary>
        /// Sends player conversation without changing campaign messages or simulation state.
        /// </summary>
        /// <param name="text">The unchanged player-entered message.</param>
        /// <returns>Whether the same connected peer accepted the outgoing message.</returns>
        public async Task<bool> SendPeerChatAsync(string text)
        {
            if (!CanSendPeerChat || string.IsNullOrWhiteSpace(text))
                return false;
            IMultiplayerPeer sendingPeer = _peer;
            await sendingPeer.SendAsync(
                new MultiplayerPacket(
                    MultiplayerMessageType.PeerChat,
                    JsonUtility.ToJson(new MultiplayerChatMessage { text = text })
                )
            );
            return ReferenceEquals(sendingPeer, _peer) && CanSendPeerChat;
        }

        /// <summary>
        /// Associates incoming text with the admitted peer's roster name.
        /// </summary>
        /// <param name="packet">The peer's conversation packet.</param>
        private void HandlePeerChat(MultiplayerPacket packet)
        {
            if (!CanSendPeerChat || Lobby == null)
                return;
            MultiplayerChatMessage message = JsonUtility.FromJson<MultiplayerChatMessage>(
                packet.Metadata
            );
            if (string.IsNullOrWhiteSpace(message?.text))
                return;
            message.sender = _role == MultiplayerRole.Host ? Lobby.guestName : Lobby.hostName;
            message.isSystem = false;
            PeerChatReceived?.Invoke(message);
        }

        /// <summary>
        /// Opens online browser conversation using the already cached store identity.
        /// </summary>
        /// <returns>The pending general-channel admission.</returns>
        public async Task OpenGeneralChatAsync()
        {
            var cancellationToken = _sessionCancellation.Token;
            try
            {
                EpicMultiplayerBackend backend = await _onlineClient.ConnectAsync();
                cancellationToken.ThrowIfCancellationRequested();
                if (!_browserOpen)
                    return;
                _backend = backend;
                if (!ReferenceEquals(_chatBackend, _backend))
                {
                    if (_chatBackend != null)
                    {
                        _chatBackend.GeneralChatReceived -= ReceiveGeneralChat;
                        _chatBackend.GeneralChatStateChanged -= HandleGeneralChatStateChanged;
                    }
                    _chatBackend = _backend;
                    _chatBackend.GeneralChatReceived += ReceiveGeneralChat;
                    _chatBackend.GeneralChatStateChanged += HandleGeneralChatStateChanged;
                    _generalChat.Clear();
                }
                await _chatBackend.OpenGeneralChatAsync();
                cancellationToken.ThrowIfCancellationRequested();
                if (!_browserOpen)
                    return;
                StateChanged?.Invoke();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested || !_browserOpen)
                    return;
                ReceiveGeneralChat(
                    new MultiplayerChatMessage
                    {
                        isSystem = true,
                        text = GameText.Label("General chat unavailable: ") + exception.Message,
                    }
                );
            }
        }

        /// <summary>
        /// Sends a plain-text browser message and records it only after service acceptance.
        /// </summary>
        /// <param name="text">The player's entered message.</param>
        /// <returns>True when the message was accepted for delivery.</returns>
        public bool SendGeneralChat(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || !IsGeneralChatConnected || PlayerSession == null)
                return false;
            try
            {
                MultiplayerChatMessage message = new MultiplayerChatMessage
                {
                    sender = PlayerSession.DisplayName,
                    text = text.Trim(),
                };
                _chatBackend.SendGeneralChat(message);
                ReceiveGeneralChat(message);
                return true;
            }
            catch (Exception exception)
            {
                SetStatus(exception.Message);
                return false;
            }
        }

        /// <summary>
        /// Appends a received general message and notifies the native browser.
        /// </summary>
        /// <param name="message">The admitted channel message.</param>
        private void ReceiveGeneralChat(MultiplayerChatMessage message)
        {
            _generalChat.Add(message);
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Refreshes browser presentation when the service reports a channel membership change.
        /// </summary>
        private void HandleGeneralChatStateChanged()
        {
            StateChanged?.Invoke();
        }
    }
}
