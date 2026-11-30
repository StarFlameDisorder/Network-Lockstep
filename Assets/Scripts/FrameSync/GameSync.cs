using System;
using System.Collections.Generic;
using System.Linq;
using Core;
using Framework;
using GameMessage;
using LobbyMessage;
using Network;
using Network.Client;
using Network.Server;
using UnityEngine;
using Google.Protobuf;
using SyncMessage;

namespace FrameSync
{
    public enum GameStatus
    {
        NotStarted,
        Started,
        Pause
    }
    
    /// <summary>
    /// 帧同步主控子系统（框架层）。
    /// 负责输入收发、完整世界帧调度、快照恢复与房间生命周期。
    /// </summary>
    public class GameSync : SubSystemBase
    {
        public override SubSystemPriority Priority => SubSystemPriority.GameSync;
        private GameClient _gameClient;

        private const int _gameFrameRate = GameConstants.GAME_FRAME_RATE;
        private static readonly int _snapshotSpacing = GameConstants.SNAPSHOT_SPACING;
        private IFrameSimulation _simulation;

        #region 调试属性（供 UI 面板读取）

        /// <summary>服务端最新帧号</summary>
        public ulong LatestServerFrameId => _latestServerFrameId;
        /// <summary>本地发送序号</summary>
        public ulong SendSeq => _sendSeq;
        /// <summary>本地已知的房间参与者名单。</summary>
        public IReadOnlyCollection<string> ParticipantNames => _participantNames;
        /// <summary>房主名</summary>
        public string OwnerName => _ownerName;
        /// <summary>已执行世界的哈希值，用于同帧一致性校验。</summary>
        public string WorldHash => _simulation.ComputeHash().ToString("X8");

#if UNITY_EDITOR
        /// <summary>完整世界帧执行后的观察事件；参数为实际执行帧号及该帧世界哈希。</summary>
        public event Action<ulong, uint> WorldFrameExecuted;
#endif

        #endregion
        
        // Update 累加器（替代协程 TimerHandle）
        private float _gameTickAccum;
        private float _heartBeatAccum;
        // 逻辑帧间隔与帧率保持单一来源（避免两处常量不一致）
        private static readonly float GAME_TICK_INTERVAL = 1f / _gameFrameRate;

        /// <summary>
        /// 绑定本局的模拟入口并注册网络消息处理。
        /// </summary>
        public void PostInit(IFrameSimulation simulation)
        {
            _simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            if (!Global.TryGet(out _gameClient))
            {
                Debug.LogError("[Client][GameSync]获取GameClient子系统错误");
                return;
            }
            
            _gameClient.RegisterHandler<GameSyncMessage>(Signals.GameSync, ReceiveMessage);//服务器消息接收
            _gameClient.RegisterHandler<PlayerJoinRoomResponse>(Signals.LobbyJoinRoom, JoinRoom);//加入房间消息
            _gameClient.RegisterHandler<PlayerLeaveRoomResponse>(Signals.LobbyLeaveRoom, LeaveRoom);//离开房间
            _gameClient.RegisterHandler<PlayerStartRoomResponse>(Signals.LobbyStartRoom, StartRoom);//开始游戏
            _gameClient.RegisterHandler<PlayerEndRoomResponse>(Signals.LobbyEndRoom, EndRoomHandler);//结束游戏
            _gameClient.RegisterHandler<GameSnapshotMessage>(Signals.GameSnapShot, ReceiveSnapshotMessage);//断线重连 收到快照
            _gameClient.RegisterHandler<DesyncNoticeMessage>(Signals.Desync, ReceiveDesyncNotice);//Desync 分歧通知

        }
        
        /// <summary>
        /// 累加器驱动：替代协程 TimerHandle，由 GameCore→SystemManager.Update 统一驱动
        /// </summary>
        public override void Update(float deltaTime)
        {
            _gameTickAccum += deltaTime;
            if (_gameTickAccum >= GAME_TICK_INTERVAL)
            {
                _gameTickAccum -= GAME_TICK_INTERVAL;
                TickGame();
            }
            
            _heartBeatAccum += deltaTime;
            if (_heartBeatAccum >= GameConstants.CLIENT_HEARTBEAT_INTERVAL)
            {
                _heartBeatAccum -= GameConstants.CLIENT_HEARTBEAT_INTERVAL;
                SendHeartBeat();
            }
        }
        
        public override void Destroy()
        {
            EndGame();
            _simulation?.ClearRound();
            _frameBuffer.Reset();
        }

        #region 房间操作
        
        private string _name = "";
        private string _ownerName = "";
        private readonly SortedSet<string> _participantNames = new(StringComparer.Ordinal);

        public void SetName(string playerName)
        {
            _name = playerName;
            _participantNames.Add(playerName);
        }
        
        private readonly FrameBuffer _frameBuffer = new();
        /// <summary>最近完成的世界帧，供调试面板读取。</summary>
        public ulong LastExecutedFrameId => _frameBuffer.LastExecutedFrameId;
        /// <summary>待执行的世界帧数，供调试面板读取。</summary>
        public int BufferedFrameCount => _frameBuffer.Count;

        private void JoinRoom(PlayerJoinRoomResponse response)
        {
            Debug.Log($"[Client][GameSync] 收到PlayerJoinRoomResponse 房主{response.Owner} 游戏已开始={response.GameStarted}");
            
            _participantNames.Clear();
            foreach (var playerName in response.Players)
            {
                _participantNames.Add(playerName);
                if (playerName != _name)
                {
                    // 大厅动态显示：其他玩家加入房间
                    DebugLogger.ClientLog("[TCP]", $"玩家 {playerName} 加入房间", "←");
                }
            }
            _ownerName = response.Owner;

            // 中途加入：游戏已开始，服务端会补发快照+历史帧，收到快照后自动进入游戏
            if (response.GameStarted)
            {
                Debug.Log("[Client][GameSync] 房间游戏已开始（中途加入），等待快照恢复");
            }
        }

        private void LeaveRoom(PlayerLeaveRoomResponse response)
        {
            Debug.Log("[Client][GameSync] 收到PlayerLeaveRoomResponse");
            // 房间通知只更新成员名单，模拟世界由已排序的世界帧推进。
            _participantNames.Remove(response.Name);

            // 大厅动态显示：其他玩家离开房间
            if (response.Name != _name)
                DebugLogger.ClientLog("[TCP]", $"玩家 {response.Name} 离开房间", "←");
        }

        /// <summary>
        /// 房间结束（服务端广播）：清理本局世界并重置帧调度
        /// </summary>
        private void EndRoomHandler(PlayerEndRoomResponse response)
        {
            Debug.Log("[Client][GameSync] 收到PlayerEndRoomResponse，房间结束，重置状态");
            _simulation.ClearRound();
            _frameBuffer.Reset();
            _commandCodec = new FrameCommandCodec();
            _latestServerFrameId = 0;
            _lastSnapshotFrameId = 0;
            _lastAppliedSnapshotFrameId = null;
            _lastHashReportedFrame = 0;
            _reportedGapFrameId = 0;
            _sendSeq = 1;
            EndGame();
        }

        private void StartRoom(PlayerStartRoomResponse response)
        {
            Debug.Log("[Client][GameSync] 收到PlayerStartRoomResponse");
            
            _simulation.StartRound(_participantNames);
            StartGame();
            
            if (_name == _ownerName)
            {
                SyncSnapshot(0, _gameClient.GetClientId());
                _lastSnapshotFrameId = 0;
            }
        }
        #endregion
        
        #region 玩家输入操作处理及心跳
        
        private UInt64 _sendSeq = 1;                   // 本地发送序号（仅用于跟踪，非帧权威）
        private UInt64 _latestServerFrameId;           // 服务端广播的最新帧号（权威）
        private UInt64 _lastSnapshotFrameId;           // 上次上报快照的帧号（避免漏报/重复上报）
        private ulong? _lastAppliedSnapshotFrameId;    // 最近一次应用（重建）的快照帧号（去重用）
        private FrameCommandCodec _commandCodec = new();

        /// <summary>按提交顺序接收本地输入，由输入编码器组装待发送帧。</summary>
        public void EnqueueCommand(InputCommand command) => _commandCodec.Enqueue(command);

        /// <summary>
        /// 发送本帧本地输入到服务器（帧号由服务端统一分配）。
        /// 不在本地预写入——严格 Lockstep 下等服务端广播后才执行。
        /// 管线化：在途输入（已发送未消费）达到 MAX_INPUT_PIPELINE 时暂停发送，
        /// 等服务端消费后再补——服务端 InputQueue 有界，tick 漂移不再无界积压（延迟有界）。
        /// </summary>
        private void SendLocalInput()
        {
            // 断线/未连接时停止发送（服务端会丢弃，且避免 UI"发"序号持续增长造成"还在发数据"的假象）
            if (_gameClient.State != GameClient.ConnectionState.Connected) return;

            // 在途输入 = 已发送帧(_sendSeq-1) - 服务端已消费帧(_latestServerFrameId)；防 ulong 下溢
            ulong sentThrough = _sendSeq > 0 ? _sendSeq - 1 : 0;
            ulong inFlight = _latestServerFrameId >= sentThrough ? 0 : sentThrough - _latestServerFrameId;
            if (inFlight >= (ulong)GameConstants.MAX_INPUT_PIPELINE)
            {
                // 管线已满（服务端消费慢于发送），暂停本帧发送，等服务端广播推进后再补
                return;
            }

            uint clientId = _gameClient.GetClientId();
            
            GameSyncMessage gameSyncMessage = new GameSyncMessage
            {
                FrameId = _sendSeq // 本地发送序号，服务端会覆盖为统一帧号
            };

            var sync = new PlayerSync
            {
                FrameId = _sendSeq,
                Name = _name
            };

            _commandCodec.WritePendingCommands(sync);

            gameSyncMessage.Players.Add(sync);
            
            // 发送到服务器（不本地预写，等待服务端广播统一帧号后再执行）
            ClientMessage message = new ClientMessage
            {
                ClientId = clientId,
                GameSyncMessage = gameSyncMessage
            };
            _gameClient.KcpSendMessage(message.ToByteArray());
            
            _sendSeq++;
        }

        /// <summary>
        /// 快照上报（D1：任意客户端定时上报，服务端缓存为权威快照，供断线重连/中途加入恢复）。
        /// 独立于输入发送，按"超过上次上报帧+间隔"触发而非取模，避免帧号批量到达跳变时漏报。
        /// </summary>
        private void TryReportSnapshot(ulong executedFrame)
        {
            if (_gameClient.State != GameClient.ConnectionState.Connected) return;

            ulong snapshotSpacing = (UInt64)(_gameFrameRate * _snapshotSpacing);
            if (executedFrame >= _lastSnapshotFrameId + snapshotSpacing)
            {
                SyncSnapshot(executedFrame, _gameClient.GetClientId());
                _lastSnapshotFrameId = executedFrame;
            }
        }

        private void SyncSnapshot(UInt64 frameId, uint clientId)
        {
            var snapshot = new GameSnapshot { FrameId = frameId };
            _simulation.WriteSnapshot(snapshot);

            ClientMessage snapMessage = new ClientMessage
            {
                ClientId = clientId,
                GameSnapshotMessage = new GameSnapshotMessage
                {
                    Snapshot = snapshot
                }
            };
            _gameClient.KcpSendMessage(snapMessage.ToByteArray());
        }
        
        private void SendHeartBeat()
        {
            // 断线/未连接时停止心跳
            if (_gameClient.State != GameClient.ConnectionState.Connected) return;

            uint clientId = _gameClient.GetClientId();
            ClientMessage message = new ClientMessage
            {
                ClientId = clientId,
                HeartBeat = new HeartBeat
                {
                    Name = _name
                }
            };
            _gameClient.KcpSendMessage(message.ToByteArray());
        }
        
        #endregion

        #region 游戏状态更新
        
        private void TickGame()
        {
            if (_status != GameStatus.Started) return;
            
            // 1. 发送本帧本地输入到服务器
            SendLocalInput();
            
            // 2. 消费完整世界帧，执行后按实际帧号上报。
            ApplyFrames();
        }

        /// <summary>上次上报哈希的已执行帧号（防止同一里程碑重复上报）</summary>
        private ulong _lastHashReportedFrame;

        /// <summary>
        /// 哈希上报（Desync 检测闭环客户端侧）：
        /// 按"已执行帧里程碑"（GameConstants.HASH_REPORT_INTERVAL 的倍数）上报，上报帧号 = 哈希实际对应的已执行帧（LastExecutedFrameId）。
        /// 所有客户端在同一批帧号上报 → 服务端可精确比对同帧哈希
        /// （修复原 ±1 容差假阳性：每帧都在变的世界上，帧号差 1 = 状态本就不同）。
        /// </summary>
        private void TryReportHash(ulong executedFrame)
        {
            if (_gameClient.State != GameClient.ConnectionState.Connected) return;
            if (executedFrame < GameConstants.HASH_REPORT_INTERVAL || executedFrame % GameConstants.HASH_REPORT_INTERVAL != 0) return;
            if (executedFrame == _lastHashReportedFrame) return;
            _lastHashReportedFrame = executedFrame;

            ClientMessage message = new ClientMessage
            {
                ClientId = _gameClient.GetClientId(),
                HashReport = new HashReportMessage
                {
                    Name = _name,
                    FrameId = executedFrame,
                    WorldHash = _simulation.ComputeHash()
                }
            };
            _gameClient.KcpSendMessage(message.ToByteArray());
        }

        /// <summary>收到服务端 Desync 分歧通知：记录分歧帧号（帧同步一致性被破坏的信号）</summary>
        private void ReceiveDesyncNotice(DesyncNoticeMessage message)
        {
            Debug.LogError($"[Client][GameSync] Desync 分歧通知！帧={message.FrameId} 详情:{message.Detail}");
        }

        private ulong _reportedGapFrameId;

        /// <summary>按全局缓冲逐帧推进，遇到世界帧缺口时等待补齐。</summary>
        private void ApplyFrames()
        {
            int bufferedFrames = _frameBuffer.Count;
            int steps = bufferedFrames > GameConstants.BUFFER_SIZE
                ? Math.Min(IntSqrt(bufferedFrames), GameConstants.MAX_CATCHUP)
                : 1;

            for (int i = 0; i < steps; i++)
            {
                if (!_frameBuffer.TryPeekNextFrame(out var inputs)) break;

                _simulation.StepFrame(_frameBuffer.NextFrameId, inputs);
                _frameBuffer.ConsumeNextFrame();

                ulong frameId = _frameBuffer.LastExecutedFrameId;
#if UNITY_EDITOR
                if (WorldFrameExecuted != null)
                    WorldFrameExecuted.Invoke(frameId, _simulation.ComputeHash());
#endif
                TryReportSnapshot(frameId);
                TryReportHash(frameId);
            }

            if (_frameBuffer.Count > 0 && _frameBuffer.MinFrameId > _frameBuffer.NextFrameId
                && _reportedGapFrameId != _frameBuffer.NextFrameId)
            {
                _reportedGapFrameId = _frameBuffer.NextFrameId;
                Debug.LogWarning(
                    $"[Client][GameSync] 世界帧缺口: 需帧{_reportedGapFrameId}，缓冲最早帧{_frameBuffer.MinFrameId}");
            }
        }

        /// <summary>整数开方，追帧预算取平方根的整数部分。</summary>
        private static int IntSqrt(int n)
        {
            if (n <= 1) return n;

            int root = n;
            int estimate = (root + 1) / 2;
            while (estimate < root)
            {
                root = estimate;
                estimate = (root + n / root) / 2;
            }
            return root;
        }

        #endregion
        
        #region 游戏包接收
        
        void ReceiveMessage(GameSyncMessage message)
        {
            BufferWorldFrame(message.FrameId, message.Players);
        }

        private void BufferWorldFrame(ulong frameId, IEnumerable<PlayerSync> players)
        {
            var inputs = new Dictionary<string, FrameInput>(StringComparer.Ordinal);
            foreach (var player in players)
                inputs.Add(player.Name, FrameCommandCodec.ToFrameInput(player));

            _frameBuffer.Push(frameId, inputs);
            _latestServerFrameId = Math.Max(_latestServerFrameId, frameId);
        }

        void ReceiveSnapshotMessage(GameSnapshotMessage message)
        {
            if (message.ContentCase == GameSnapshotMessage.ContentOneofCase.Snapshot)
            {
                ApplySnapshot(message.Snapshot);
            }
            else if (message.ContentCase == GameSnapshotMessage.ContentOneofCase.Frames)
            {
                HandleReplayFrames(message.Frames);
            }
            else
            {
                Debug.LogError("[Client][GameSync] ReceiveSnapshotMessage:未知类型" + message.ContentCase + BitConverter.ToString(message.ToByteArray()));
            }
        }

        /// <summary>
        /// 应用权威快照：断线重连/中途加入时清空本地所有内容，从快照全量重建
        /// </summary>
        private void ApplySnapshot(GameSnapshot snapshot)
        {
            // 快照去重：重复加入/重连触发服务端重复补发同一份快照时，
            // 同一恢复点只交付给本局模拟一次。
            if (_lastAppliedSnapshotFrameId.HasValue && _lastAppliedSnapshotFrameId.Value >= snapshot.FrameId)
            {
                Debug.LogWarning($"[Client][GameSync] 跳过重复快照 帧={snapshot.FrameId} (已应用{_lastAppliedSnapshotFrameId})");
                return;
            }

            _simulation.RestoreSnapshot(snapshot);
            _frameBuffer.Reset(snapshot.FrameId);
            _latestServerFrameId = Math.Max(_latestServerFrameId, snapshot.FrameId);
            _lastSnapshotFrameId = snapshot.FrameId;
            _lastAppliedSnapshotFrameId = snapshot.FrameId;
            _lastHashReportedFrame = 0;
            _reportedGapFrameId = 0;

            AlignSendSeqToServerFrame();

            Debug.Log("[Client][GameSync] 断线重连/中途加入-开始游戏");
            StartGame();
        }

        /// <summary>从补发包还原完整世界帧，复用实时广播的入缓冲入口。</summary>
        private void HandleReplayFrames(GameMessage.GameFrame frames)
        {
            foreach (var frame in frames.Players.GroupBy(player => player.FrameId))
                BufferWorldFrame(frame.Key, frame);

            _latestServerFrameId = Math.Max(_latestServerFrameId, frames.FrameId);
            AlignSendSeqToServerFrame();
        }

        /// <summary>
        /// 发送序号与权威帧号对齐：避免重连后"发"从 0/1 重新开始造成帧号错乱观感
        /// （服务端广播时会用统一帧号覆盖客户端序号，此处仅用于展示与发送跟踪）
        /// </summary>
        private void AlignSendSeqToServerFrame()
        {
            if (_sendSeq <= _latestServerFrameId)
                _sendSeq = _latestServerFrameId + 1;
        }
        #endregion
        
        #region 游戏状态及触发器
        
        public event Action GameStartEvent;
        public event Action GamePauseEvent;
        public event Action GameContinueEvent;
        
        GameStatus _status = GameStatus.NotStarted;

        public GameStatus GetStatus()
        {
            return _status;
        }

        public void StartGame()
        {
            _status = GameStatus.Started;
            GameStartEvent?.Invoke();
        }
        
        public void PauseGame()
        {
            _status = GameStatus.Pause;
            GamePauseEvent?.Invoke();
        }

        public void ContinueGame()
        {
            _status = GameStatus.Started;
            GameContinueEvent?.Invoke();
        }

        public void EndGame()
        {
            _status = GameStatus.NotStarted;
        }
        
        #endregion
        
    }
}
