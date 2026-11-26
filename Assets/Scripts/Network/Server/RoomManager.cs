using System;
using System.Collections.Generic;
using System.Linq;
using Core;
using GameMessage;
using Google.Protobuf;
using LobbyMessage;
using SyncMessage;
using UnityEngine;

namespace Network.Server
{
    /// <summary>
    /// 玩家会话数据（供调试面板读取）
    /// </summary>
    public class PlayerSession
    {
        public uint Id;                              // 玩家 ID（服务端内部分配）
        public uint ClientId;                        // 客户端网络 ID
        public string Name;                           // 玩家名称
        public long ActiveTime;                       // 上次活跃时间（毫秒时间戳）
        public ulong LastFrameId;                     // 最新收到的客户端发送序号
        public bool Online;                           // 是否在线
        public float SecondsSinceHeartbeat => (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ActiveTime) / 1000f;

        public Queue<PlayerSync> InputQueue = new();           // 待广播的帧输入队列（每帧消费一个）
        public int InputQueueCount => InputQueue.Count;
        public bool Joining;                                    // 恢复期间不参与帧等待，收到首个输入后结束
        public bool AwaitingSnapshot;                           // 等待可完整补帧的恢复点
    }

    /// <summary>
    /// 房间管理器：房间生命周期 + 玩家会话 + 帧广播 + 心跳检测 + 快照
    /// 移植自 C++/Qt RoomManager
    /// 
    /// 线程模型（2026-08-02 重构）：
    /// - 所有方法均由主线程调用（GameServer.Update → Tick，网络事件经 Dispatcher 主线程派发）
    /// - 不再使用 System.Timers.Timer 后台线程，消除字典并发竞态
    /// - 断线重连复用玩家会话，历史帧由房间统一保留。
    /// </summary>
    public class RoomManager
    {
        #region 属性

        // 玩家管理
        private readonly Dictionary<uint, uint> _playerByClient = new();  // clientId → playerId
        private readonly Dictionary<uint, PlayerSession> _players = new(); // playerId → PlayerSession
        private uint _nextPlayerId = 1;

        // 游戏状态
        private GameSnapshot _gameSnapshot;
        private readonly Queue<GameSyncMessage> _frameHistory = new();
        private bool _isRunning;
        private ulong _serverFrameId;                     // 服务端全局帧号（统一分配）
        private ulong _sendIndex;

        // 主线程驱动累加器（替代 System.Timers.Timer）
        private float _timeSinceBroadcast;         // 距上次帧广播的时间（限速：不短于一个帧间隔）
        private float _heartbeatAccum;
        private int _gameFrameRate = GameConstants.GAME_FRAME_RATE;
        private float _heartbeatTimeoutMs = 4000f;

        // 事件：向外发送消息
        public event Action<uint, byte[]> OnSendTcp;
        public event Action<uint, byte[]> OnSendKcp;
        public event Action<uint> OnRemoveClient;

        /// <summary>房间是否运行中</summary>
        public bool IsRunning => _isRunning;
        /// <summary>服务端全局帧号</summary>
        public ulong ServerFrameId => _serverFrameId;
        /// <summary>当前玩家列表快照（只读副本）</summary>
        public IReadOnlyList<PlayerSession> Players => _players.Values.ToList().AsReadOnly();
        /// <summary>游戏帧率</summary>
        public int GameFrameRate => _gameFrameRate;
        /// <summary>玩家数量</summary>
        public int PlayerCount => _players.Count;
        /// <summary>房主名称（playerId=1 的玩家）</summary>
        public string OwnerName => _players.TryGetValue(1, out var p) ? p.Name : "";

        #endregion

        #region 生命周期

        /// <summary>
        /// 初始化房间管理器
        /// </summary>
        /// <param name="gameFrameRate">游戏帧率</param>
        /// <param name="heartbeatTimeoutSec">心跳超时时间（秒）</param>
        public void Initialize(int gameFrameRate = GameConstants.GAME_FRAME_RATE, float heartbeatTimeoutSec = 4f)
        {
            _gameFrameRate = gameFrameRate;
            _heartbeatTimeoutMs = heartbeatTimeoutSec * 1000f;
        }

        public void Start()
        {
            _timeSinceBroadcast = 0;
            _heartbeatAccum = 0;
        }

        public void Stop()
        {
            _isRunning = false;
            _timeSinceBroadcast = 0;
            _heartbeatAccum = 0;
        }

        /// <summary>
        /// 主线程逐帧驱动（由 GameServer.Update 调用）：心跳检测 + 帧广播（限速事件驱动）
        /// </summary>
        public void Tick(float deltaTime)
        {
            // 心跳超时检测（节流 1s，大厅阶段也生效）
            _heartbeatAccum += deltaTime;
            if (_heartbeatAccum >= GameConstants.SERVER_HEARTBEAT_CHECK_INTERVAL)
            {
                _heartbeatAccum = 0;
                CheckHeartbeatTimeout();
                CheckInputQueueBacklog();
            }

            // 帧广播：限速事件驱动——主循环负责在"距上帧 ≥ 帧间隔"时尝试广播
            // （输入到达时 ReceiveGameSync 也会立即尝试，见 TryBroadcastGameSync）
            _timeSinceBroadcast += deltaTime;
            TryBroadcastGameSync();
        }

        #endregion

        #region 大厅操作

        /// <summary>
        /// 处理大厅同步消息（TCP）：加入/离开/开始/结束房间
        /// </summary>
        public void HandleLobbySync(uint clientId, LobbySyncRequest message)
        {
            switch (message.ContentCase)
            {
                case LobbySyncRequest.ContentOneofCase.JoinRoom:
                    JoinRoom(message.JoinRoom.Name, clientId);
                    break;
                case LobbySyncRequest.ContentOneofCase.LeaveRoom:
                    LeaveRoom(message.LeaveRoom.Name, clientId);
                    break;
                case LobbySyncRequest.ContentOneofCase.StartRoom:
                    StartRoom(message.StartRoom.Name);
                    break;
                case LobbySyncRequest.ContentOneofCase.EndRoom:
                    EndRoom();
                    break;
                default:
                    Debug.LogError($"[Server][RoomManager] 未知大厅消息类型: {message.ContentCase}");
                    break;
            }
        }

        private void JoinRoom(string name, uint clientId)
        {
            uint playerId = GetPlayerIdByName(name);
            bool isReconnect = playerId != 0;
            bool isMidGameJoin = !isReconnect && _isRunning;

            if (!isReconnect)
            {
                playerId = _nextPlayerId++;
            }

            PlayerSession player;
            if (isReconnect)
            {
                // 断线重连复用原会话，更新网络身份。
                player = _players[playerId];
                player.ClientId = clientId;
                player.InputQueue.Clear(); // 清空断线前的过期输入
            }
            else
            {
                player = new PlayerSession
                {
                    Id = playerId,
                    ClientId = clientId,
                    Name = name
                };
                _players[playerId] = player;
            }
            player.Online = true;
            player.ActiveTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // 游戏运行中加入（重连/中途加入）：恢复期间不参与 Lockstep 帧等待，避免卡住全房间
            player.Joining = _isRunning;
            player.AwaitingSnapshot = _isRunning;

            _playerByClient[clientId] = playerId;

            Debug.Log($"[Server][RoomManager] 玩家加入: {name} clientId={clientId} playerId={playerId} 总数={_players.Count} 重连={isReconnect} 中途加入={isMidGameJoin}");

            // 广播玩家列表给所有人（含游戏是否已开始，供中途加入客户端判断）
            var joinMessage = new ServerMessage
            {
                LobbySync = new LobbySyncResponse
                {
                    JoinRoom = new PlayerJoinRoomResponse
                    {
                        Owner = _players.ContainsKey(1) ? _players[1].Name : "",
                        GameStarted = _isRunning
                    }
                }
            };
            foreach (var p in _players.Values)
                joinMessage.LobbySync.JoinRoom.Players.Add(p.Name);

            BroadcastTcp(joinMessage);

            // 游戏运行中：断线重连 或 中途加入 → 补发快照和历史帧
            if (_isRunning)
            {
                SendReconnectData();
            }
        }

        private void LeaveRoom(string name, uint clientId)
        {
            if (!_playerByClient.TryGetValue(clientId, out uint playerId))
            {
                Debug.LogError($"[Server][RoomManager] LeaveRoom 找不到 clientId={clientId}");
                return;
            }

            _players.Remove(playerId);
            _playerByClient.Remove(clientId);
            Debug.Log($"[Server][RoomManager] 玩家离开: {name} clientId={clientId}");

            // 广播离开消息，其他客户端据此刷新大厅显示
            var msg = new ServerMessage
            {
                LobbySync = new LobbySyncResponse
                {
                    LeaveRoom = new PlayerLeaveRoomResponse { Name = name }
                }
            };
            BroadcastTcp(msg);

            if (_players.Count == 0)
                EndRoom();
        }

        private void StartRoom(string name)
        {
            _isRunning = true;
            _gameSnapshot = null;
            _frameHistory.Clear();
            _serverFrameId = 0;
            _sendIndex = 0;

            var msg = new ServerMessage
            {
                LobbySync = new LobbySyncResponse
                {
                    StartRoom = new PlayerStartRoomResponse
                    {
                        Name = _players.ContainsKey(1) ? _players[1].Name : name
                    }
                }
            };

            BroadcastTcp(msg);
            Debug.Log($"[Server][RoomManager] 房间开始: {name}");
        }

        private void EndRoom()
        {
            _isRunning = false;
            _gameSnapshot = null;
            _frameHistory.Clear();
            _serverFrameId = 0;
            _sendIndex = 0;

            foreach (var p in _players.Values)
            {
                p.InputQueue.Clear();
                p.Joining = false;
                p.AwaitingSnapshot = false;
            }

            // 广播房间结束，客户端据此重置游戏状态
            var msg = new ServerMessage
            {
                LobbySync = new LobbySyncResponse
                {
                    EndRoom = new PlayerEndRoomResponse { Name = "" }
                }
            };
            BroadcastTcp(msg);
            Debug.Log("[Server][RoomManager] 房间结束");
        }

        #endregion

        #region 游戏同步

        public void ReceiveGameSync(uint clientId, GameSyncMessage message)
        {
            if (!_playerByClient.TryGetValue(clientId, out uint playerId)) return;
            var player = _players[playerId];
            if (player.AwaitingSnapshot) return;

            if (message.Players.Count > 0)
            {
                var sync = message.Players[0]; // 每个客户端只发送自己的操作
                sync.Name = player.Name;
                player.LastFrameId = sync.FrameId; // 记录客户端发送序号（调试用）

                // 首个输入到达：加入中状态结束，正式参与帧同步
                player.Joining = false;

                // 入队等待下一帧广播统一分配服务端帧号
                player.InputQueue.Enqueue(sync);

                // 限速事件驱动：输入到达即尝试广播（若已就绪且距上帧 ≥ 帧间隔，立即广播而非等下个 tick）
                TryBroadcastGameSync();
            }
        }

        public void ReceiveSnapshot(uint clientId, GameSnapshotMessage message)
        {
            if (message.ContentCase != GameSnapshotMessage.ContentOneofCase.Snapshot)
            {
                Debug.LogError($"[Server][RoomManager] 快照错误类型 clientId={clientId}");
                return;
            }

            var snapshot = message.Snapshot;

            // 防御：快照帧号超前于当前服务端帧 = 客户端失步残留（如房间重启后旧客户端上报），
            // 接受会毒化快照缓存，导致后续重连补发为空、客户端永远等不到目标帧
            if (snapshot.FrameId > _serverFrameId)
            {
                Debug.LogWarning($"[Server][RoomManager] 拒绝异常快照 帧={snapshot.FrameId} 当前服务端帧={_serverFrameId} clientId={clientId}");
                return;
            }

            // 较慢客户端上报的快照不能覆盖已经保存的较新恢复点。
            if (_gameSnapshot != null && snapshot.FrameId <= _gameSnapshot.FrameId) return;
            _gameSnapshot = snapshot;

            Debug.Log($"[Server][RoomManager] 收到快照 clientId={clientId} 玩家数={snapshot.PlayerSSs.Count} 帧={snapshot.FrameId}");

            if (_players.Values.Any(player => player.Online && player.AwaitingSnapshot))
                SendReconnectData();
        }

        public void ReceiveHeartBeat(uint clientId, HeartBeat message)
        {
            if (!_playerByClient.TryGetValue(clientId, out uint playerId)) return;
            var player = _players[playerId];
            player.ActiveTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            player.Online = true;
        }

        /// <summary>各玩家最近一次哈希上报（Name → 帧号+哈希），Desync 比对用</summary>
        private readonly Dictionary<string, (ulong frameId, uint hash)> _playerHashes = new();

        /// <summary>
        /// 接收客户端哈希上报并跨客户端比对（Desync 检测闭环）：
        /// 只比对**同一帧号**的哈希——客户端按"已执行帧里程碑"（30 的倍数）上报，
        /// 帧号相同 = 状态帧相同，才可比较；帧号不同（两客户端执行进度差）跳过，等待对齐。
        /// （修复原 ±1 容差假阳性：每帧都在变的世界上，帧号差 1 = 状态本就不同，直接比对必然误报。）
        /// 不一致 → 判定分歧，广播 DesyncNotice。帧同步最怕静默分歧，此比对 + 分歧帧号记录是底线保障。
        /// </summary>
        public void ReceiveHashReport(uint clientId, HashReportMessage message)
        {
            if (!_playerByClient.TryGetValue(clientId, out uint playerId)) return;
            var player = _players[playerId];
            if (player.Name != message.Name) return; // 简单身份校验

            _playerHashes[player.Name] = (message.FrameId, message.WorldHash);

            // 以刚收到的上报为基准，与其他玩家**同帧号**的上报比对
            foreach (var (name, other) in _playerHashes)
            {
                if (name == player.Name) continue;
                if (other.frameId != message.FrameId) continue; // 帧号不同：跳过，等对齐后再比

                if (other.hash != message.WorldHash)
                {
                    string detail = $"帧={message.FrameId} {player.Name}={message.WorldHash:X8} vs {name}={other.hash:X8}";
                    Debug.LogError($"[Server][RoomManager] Desync 检测到分歧！{detail}");
                    BroadcastDesyncNotice(message.FrameId, detail);
                }
            }
        }

        /// <summary>广播 Desync 分歧通知给所有在线客户端（客户端据此日志/UI 标记分歧）</summary>
        private void BroadcastDesyncNotice(ulong frameId, string detail)
        {
            var msg = new ServerMessage
            {
                DesyncNotice = new DesyncNoticeMessage
                {
                    FrameId = frameId,
                    Detail = detail
                }
            };
            byte[] data = msg.ToByteArray();
            foreach (var p in _players.Values)
            {
                if (p.Online) OnSendKcp?.Invoke(p.ClientId, data);
            }
        }

        #endregion

        #region 断线处理

        public void HandleClientDisconnection(uint clientId)
        {
            if (!_playerByClient.TryGetValue(clientId, out uint playerId)) return;
            var player = _players[playerId];

            if (player.Online)
            {
                player.Online = false;
                Debug.Log($"[Server][RoomManager] {player.Name} TCP 断开，标记离线");
            }
            _playerByClient.Remove(clientId);
            OnRemoveClient?.Invoke(clientId);
        }

        #endregion

        #region 心跳检测

        private void CheckHeartbeatTimeout()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var player in _players.Values)
            {
                if (player.Online && now - player.ActiveTime > _heartbeatTimeoutMs)
                {
                    player.Online = false;
                    Debug.Log($"[Server][RoomManager] {player.Name} 心跳超时，标记离线");
                    OnRemoveClient?.Invoke(player.ClientId);
                }
            }
        }

        /// <summary>
        /// 输入队列深度诊断；超过提示阈值不代表持续增长，需结合后续队列深度和世界帧进度判断。
        /// </summary>
        private void CheckInputQueueBacklog()
        {
            foreach (var player in _players.Values)
            {
                if (player.InputQueue.Count > GameConstants.INPUT_QUEUE_WARN_THRESHOLD)
                {
                    Debug.LogWarning($"[Server][RoomManager] 输入队列偏深 {player.Name}={player.InputQueue.Count}条"
                        + $"（提示阈值{GameConstants.INPUT_QUEUE_WARN_THRESHOLD}，客户端在途输入上限{GameConstants.MAX_INPUT_PIPELINE}）；"
                        + $"世界帧={_serverFrameId}。请观察队列是否持续增长或世界帧停滞。");
                }
            }
        }

        #endregion

        #region 帧广播

        /// <summary>
        /// 限速事件驱动的广播入口：
        /// 广播条件 = 距上帧 ≥ 帧间隔（正常限速 30fps 封顶） **或** 任一玩家输入队列积压 ≥ 阈值（排空优先）。
        /// 后者让服务端在客户端领先时立即跟进，延迟保持 ~1 帧而不是涨到管线深度（3 帧）；
        /// 帧率临时超过 30fps 无害——确定性只看帧号，客户端按自己节奏执行缓冲。
        /// 由 Tick（主循环）与 ReceiveGameSync（输入到达）共同触发。
        /// </summary>
        private void TryBroadcastGameSync()
        {
            if (_timeSinceBroadcast < 1f / _gameFrameRate && MaxInputQueueDepth() < GameConstants.SERVER_BROADCAST_DRAIN_QUEUE)
                return; // 限速窗口内且无积压：等下一轮
            BroadcastGameSync();
        }

        /// <summary>当前参与玩家中输入队列的最大深度（积压判定用；Joining 恢复中玩家不计）</summary>
        private int MaxInputQueueDepth()
        {
            int max = 0;
            foreach (var player in _players.Values)
            {
                if (!player.Online || player.Joining) continue;
                if (player.InputQueue.Count > max) max = player.InputQueue.Count;
            }
            return max;
        }

        private void BroadcastGameSync()
        {
            // 严格帧同步：等待所有"参与中"的在线玩家至少有一个输入才广播
            // （重连/中途加入恢复中的玩家 Joining=true，不参与等待，避免恢复期卡住全房间）
            var onlinePlayers = _players.Values.Where(p => p.Online).ToList();
            var activePlayers = onlinePlayers.Where(p => !p.Joining).ToList();
            if (activePlayers.Count == 0) return;

            bool allReady = activePlayers.All(p => p.InputQueue.Count > 0);
            if (!allReady)
            {
                // 未全部就绪，等待下一轮
                return;
            }

            _timeSinceBroadcast = 0; // 成功广播：重置限速计时
            _serverFrameId++;

            string log = $"{_sendIndex}(帧{_serverFrameId}):";
            _sendIndex++;

            var syncMessage = new ServerMessage();
            var gameSync = new GameSyncMessage
            {
                FrameId = _serverFrameId // 消息级帧号，客户端用于同步
            };
            syncMessage.GameSyncMessage = gameSync;

            foreach (var player in activePlayers)
            {
                var sync = player.InputQueue.Dequeue();
                sync.FrameId = _serverFrameId; // 服务端统一分配帧号

                log += $" {sync.Name}:{sync.Commands.Count}cmd";
                gameSync.Players.Add(sync);
            }

            // 保存完整广播，补发时保留原帧的参与玩家和命令。
            _frameHistory.Enqueue(gameSync);
            if (_frameHistory.Count > GameConstants.MAX_CACHED_FRAMES)
                _frameHistory.Dequeue();

            // Debug.Log($"[Server][RoomManager] {log}");

            byte[] data = syncMessage.ToByteArray();
            // 补发结束后立即接续实时帧。首条输入到达前仍可收帧。
            foreach (var player in onlinePlayers)
            {
                if (!player.AwaitingSnapshot)
                    OnSendKcp?.Invoke(player.ClientId, data);
            }
        }

        #endregion

        #region 辅助方法

        private void SendReconnectData()
        {
            if (_gameSnapshot == null)
            {
                return;
            }

            ulong resumeFrom = _gameSnapshot.FrameId + 1;
            if (_frameHistory.TryPeek(out var oldest) && oldest.FrameId > resumeFrom)
            {
                Debug.LogWarning($"[Server][RoomManager] 世界帧{resumeFrom}已超出补帧缓存，最早保留{oldest.FrameId}");
                return;
            }

            // 所有在线客户端从同一个世界帧恢复，再执行该帧之后的历史帧。
            var snapMsg = new ServerMessage
            {
                GameSnapshotMessage = new GameSnapshotMessage
                {
                    Snapshot = new GameSnapshot
                    {
                        FrameId = _gameSnapshot.FrameId,
                    }
                }
            };

            foreach (var ss in _gameSnapshot.PlayerSSs)
            {
                var ps = new PlayerSnapshotSync
                {
                    Name = ss.Name,
                    FrameId = ss.FrameId,
                    Pos = ss.Pos,
                    Velocity = ss.Velocity,
                    // 玩家记录与世界快照使用同一恢复点。
                    LastFrameId = _gameSnapshot.FrameId
                };

                snapMsg.GameSnapshotMessage.Snapshot.PlayerSSs.Add(ps);
            }

            // 物品快照一并广播（协作搬运 demo：重连/中途加入后客户端需按物品快照重建世界）
            foreach (var ss in _gameSnapshot.ItemSSs)
            {
                snapMsg.GameSnapshotMessage.Snapshot.ItemSSs.Add(ss);
            }

            BroadcastKcp(snapMsg.ToByteArray());

            // 沿用补发包的玩家输入列表，同一个世界帧的所有输入放在同一个包。
            const int maxInputsPerPacket = 10;
            var replay = new GameFrame { FrameId = _serverFrameId };
            var framesMsg = new ServerMessage
            {
                GameSnapshotMessage = new GameSnapshotMessage { Frames = replay }
            };
            foreach (var frame in _frameHistory)
            {
                if (frame.FrameId < resumeFrom) continue;

                replay.Players.AddRange(frame.Players);
                if (replay.Players.Count >= maxInputsPerPacket)
                {
                    BroadcastKcp(framesMsg.ToByteArray());
                    replay.Players.Clear();
                }
            }

            if (replay.Players.Count > 0)
                BroadcastKcp(framesMsg.ToByteArray());

            foreach (var player in _players.Values)
            {
                if (player.Online)
                    player.AwaitingSnapshot = false;
            }

            Debug.Log($"[Server][RoomManager] 已向在线客户端补发世界帧，快照帧={_gameSnapshot.FrameId}，补帧至={_serverFrameId}");
        }

        /// <summary>向所有在线客户端广播（KCP）</summary>
        private void BroadcastKcp(byte[] data)
        {
            foreach (var p in _players.Values)
            {
                if (p.Online)
                    OnSendKcp?.Invoke(p.ClientId, data);
            }
        }

        private uint GetPlayerIdByName(string name)
        {
            foreach (var (id, p) in _players)
            {
                if (p.Name == name) return id;
            }
            return 0;
        }

        private void BroadcastTcp(ServerMessage message)
        {
            byte[] data = message.ToByteArray();
            foreach (var player in _players.Values)
            {
                OnSendTcp?.Invoke(player.ClientId, data);
            }
        }

        #endregion
    }
}
