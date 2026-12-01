using System;
using System.Collections.Generic;
using Google.Protobuf;
using LobbyMessage;
using Network.Server;
using SyncMessage;

namespace Network.Client
{
    /// <summary>发送房间操作，维护服务端确认的成员名单与开局状态。</summary>
    public sealed class ClientRoom
    {
        private readonly GameClient _client;
        private readonly SortedSet<string> _participants = new(StringComparer.Ordinal);

        public string LocalName { get; private set; } = "";
        public string OwnerName { get; private set; } = "";
        public IReadOnlyCollection<string> ParticipantNames => _participants;
        public bool IsRunning { get; private set; }

        /// <summary>正常开局时交付成员名单，并指明本机是否负责上报初始快照。</summary>
        public event Action<IReadOnlyCollection<string>, bool> RoundStarted;
        public event Action RoundEnded;

        internal ClientRoom(GameClient client)
        {
            _client = client;
            client.RegisterHandler<PlayerJoinRoomResponse>(Signals.LobbyJoinRoom, OnJoined);
            client.RegisterHandler<PlayerLeaveRoomResponse>(Signals.LobbyLeaveRoom, OnLeft);
            client.RegisterHandler<PlayerStartRoomResponse>(Signals.LobbyStartRoom, OnStarted);
            client.RegisterHandler<PlayerEndRoomResponse>(Signals.LobbyEndRoom, _ => EndRound());
        }

        /// <summary>请求以指定名字加入房间；返回 TCP 发送结果。</summary>
        public bool Join(string name)
        {
            if (!Send(new LobbySyncRequest { JoinRoom = new PlayerJoinRoomRequest { Name = name } }))
                return false;
            LocalName = name;
            return true;
        }

        /// <summary>请求离房；服务端从广播名单移除本机后，本机收不到离房广播。</summary>
        public bool Leave()
        {
            if (!Send(new LobbySyncRequest { LeaveRoom = new PlayerLeaveRoomRequest { Name = LocalName } }))
                return false;
            Reset();
            return true;
        }

        public bool RequestStart() =>
            Send(new LobbySyncRequest { StartRoom = new PlayerStartRoomRequest { Name = LocalName } });

        private bool Send(LobbySyncRequest request) =>
            _client.TcpSendMessage(new ClientMessage { ClientId = _client.GetClientId(), LobbySync = request }.ToByteArray());

        private void OnJoined(PlayerJoinRoomResponse response)
        {
            foreach (var name in response.Players)
                if (name != LocalName && !_participants.Contains(name))
                    DebugLogger.ClientLog("[TCP]", $"玩家 {name} 加入房间", "←");

            _participants.Clear();
            _participants.UnionWith(response.Players);
            OwnerName = response.Owner;
            // 中途加入仅更新房间信息，本机从服务端快照恢复后再推进。
            IsRunning = response.GameStarted;
        }

        private void OnLeft(PlayerLeaveRoomResponse response)
        {
            if (response.Name == LocalName)
            {
                Reset();
                return;
            }
            _participants.Remove(response.Name);
            if (OwnerName == response.Name) OwnerName = "";
            DebugLogger.ClientLog("[TCP]", $"玩家 {response.Name} 离开房间", "←");
        }

        private void OnStarted(PlayerStartRoomResponse response)
        {
            OwnerName = response.Name;
            IsRunning = true;
            RoundStarted?.Invoke(_participants, LocalName == OwnerName);
        }

        private void EndRound()
        {
            IsRunning = false;
            RoundEnded?.Invoke();
        }

        /// <summary>本机离房或断开连接时清理房间与本局模拟。</summary>
        internal void Reset()
        {
            _participants.Clear();
            OwnerName = "";
            EndRound();
        }
    }
}
