#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using Core;
using FrameSync;
using Google.Protobuf;
using LobbyMessage;
using Network.Client;
using SyncMessage;
using Unity.Multiplayer.PlayMode;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DevelopDebug
{
    /// <summary>
    /// 编辑器自动联机：按 Host / Client 标签启动服务器、连接、入房，至少两端在线后自动开始游戏。
    /// 仅负责启动，不执行自动化测试或自动重连。
    /// </summary>
    public sealed class NetworkAutoStart : MonoBehaviour
    {
        private enum Stage { Core, Connect, Join, Start, Finished }

        private const double StageTimeout = 45;
        private const double RetryInterval = 3;
        private const string ToggleMenu = "Tools/自动联机（播放时启用）";

        /// <summary>将 Library/VP 下的虚拟项目定位到主项目，共享一份本机开关文件。</summary>
        private static string PreferencePath
        {
            get
            {
                var project = Directory.GetParent(Application.dataPath);
                if (project.Parent?.Name == "VP" && project.Parent.Parent?.Name == "Library")
                    project = project.Parent.Parent.Parent;
                return Path.Combine(project.FullName, "UserSettings", "NetworkAutoStart.enabled");
            }
        }

        /// <summary>自动联机开关，默认开启；只在进入 Play 时读取。</summary>
        private static bool AutoStartEnabled => !File.Exists(PreferencePath)
            || string.Equals(File.ReadAllText(PreferencePath).Trim(), "true", StringComparison.OrdinalIgnoreCase);
        private GameCore _core;
        private string _role;
        private Stage _stage;
        private double _deadline;
        private double _nextConnect;

        /// <summary>切换本机当前项目的自动联机偏好，不修改场景或项目资源。</summary>
        [MenuItem(ToggleMenu)]
        private static void ToggleAutoStart()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            bool enabled = !AutoStartEnabled;
            Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath));
            File.WriteAllText(PreferencePath, enabled ? "true" : "false");
            Menu.SetChecked(ToggleMenu, AutoStartEnabled);
        }

        [MenuItem(ToggleMenu, true)]
        private static bool ValidateAutoStartToggle()
        {
            Menu.SetChecked(ToggleMenu, AutoStartEnabled);
            return !EditorApplication.isPlayingOrWillChangePlaymode;
        }

        /// <summary>在具备网络核心且实例配置了联机标签时创建临时驱动，兼容虚拟编辑器临时场景。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var tags = CurrentPlayer.Tags;
            bool enabled = AutoStartEnabled;
            Debug.Log($"[Client][NetworkAutoStart] 启动入口：主编辑器={CurrentPlayer.IsMainEditor}，"
                + $"开关={enabled}，Tags=[{string.Join(",", tags)}]，场景={SceneManager.GetActiveScene().path}，配置={PreferencePath}");
            if (!enabled)
            {
                Debug.Log("[Client][NetworkAutoStart] 已跳过：自动联机开关关闭。");
                return;
            }
            bool host = tags.Contains("Host", StringComparer.Ordinal);
            bool client = tags.Contains("Client", StringComparer.Ordinal);
            if (!host && !client)
            {
                Debug.LogWarning("[Client][NetworkAutoStart] 已跳过：当前实例没有 Host 或 Client 标签，请检查实际运行的 Scenario。");
                return;
            }
            if (host && client)
            {
                Debug.LogError("[Client][NetworkAutoStart] 启动失败：同一实例不能同时配置 Host 和 Client。");
                return;
            }
            // 虚拟编辑器可以使用临时备份场景路径，按已初始化的网络核心判断能力。
            var core = FindAnyObjectByType<GameCore>();
            if (core == null || core.GameClient == null || core.GameServer == null || core.GameSync == null)
            {
                Debug.LogWarning("[Client][NetworkAutoStart] 已跳过：场景没有已初始化的网络 GameCore，请检查启动场景和网络开关。");
                return;
            }
            if (FindAnyObjectByType<NetworkAutoStart>() != null) return;
            var driver = new GameObject("NetworkAutoStart").AddComponent<NetworkAutoStart>();
            driver._role = host ? "Host" : "Client";
            driver.Enter(Stage.Core);
        }

        private void Update()
        {
            if (_stage == Stage.Finished) return;
            if (Time.realtimeSinceStartupAsDouble > _deadline)
            {
                Fail($"阶段 {_stage} 超时；请检查两端标签、服务器和连接日志。");
                return;
            }
            try
            {
                Step();
            }
            catch (Exception exception)
            {
                Fail($"阶段 {_stage} 异常：{exception}");
            }
        }

        /// <summary>等待实际连接与房间响应推进阶段，不以固定延迟代替成功条件。</summary>
        private void Step()
        {
            switch (_stage)
            {
                case Stage.Core:
                    // 查找场景已有核心，避免单例访问器隐式创建无配置的 GameCore。
                    _core = FindAnyObjectByType<GameCore>();
                    if (_core == null || _core.GameClient == null || _core.GameSync == null
                        || _core.GameServer == null) return;
                    if (_core.GameClient.TcpIsConnected() || _core.GameServer.IsRunning)
                    {
                        Fail("自动联机需要从未连接、服务器未启动的场景运行。");
                        return;
                    }
                    if (_role == "Host") _core.GameServer.StartServer();
                    Enter(Stage.Connect);
                    break;
                case Stage.Connect:
                    if (_core.GameClient.State == GameClient.ConnectionState.Connected)
                    {
                        _core.GameSync.SetName(_role);
                        SendLobby(new LobbySyncRequest
                        {
                            JoinRoom = new PlayerJoinRoomRequest { Name = _role }
                        });
                        Enter(Stage.Join);
                        return;
                    }
                    // TCP 已建立时等待握手，避免反复重连清空尚未处理的响应。
                    if (_core.GameClient.TcpIsConnected()
                        || Time.realtimeSinceStartupAsDouble < _nextConnect) return;
                    _nextConnect = Time.realtimeSinceStartupAsDouble + RetryInterval;
                    try
                    {
                        _core.GameClient.StartLink("127.0.0.1", _core.GameServer.TcpPort,
                            _core.GameServer.KcpPort);
                    }
                    catch (SocketException)
                    {
                        // 额外编辑器可能先启动；连接被拒绝时允许在阶段期限内重试。
                        Debug.LogWarning($"[Client][NetworkAutoStart][{_role}] 服务器尚不可连接，等待重试。");
                    }
                    break;
                case Stage.Join:
                    var sync = _core.GameSync;
                    // 同一轮网络分发可能同时处理入房和开始响应，开始后大厅名单会被清空。
                    if (sync.GetStatus() == GameStatus.Started)
                    {
                        Enter(Stage.Start);
                        return;
                    }
                    // 房主信息来自入房响应；SetName 写入的本地名单不能代表已成功入房。
                    if (string.IsNullOrEmpty(sync.OwnerName)) return;
                    // 仅 Host 发起开始请求，避免多个启动驱动重复开始房间。
                    // 使用服务端在线名单判断就绪，不将联机角色标签当作玩家昵称约束。
                    if (_role == "Host")
                    {
                        var room = _core.GameServer.Room;
                        if (!room.IsRunning)
                        {
                            if (room.Players.Count(player => player.Online) < 2) return;
                            SendLobby(new LobbySyncRequest
                            {
                                StartRoom = new PlayerStartRoomRequest { Name = _role }
                            });
                            Debug.Log("[Client][NetworkAutoStart][Host] 至少两人在线，已发送自动开始游戏请求。");
                        }
                    }
                    Enter(Stage.Start);
                    break;
                case Stage.Start:
                    if (_core.GameSync.GetStatus() != GameStatus.Started) return;
                    _stage = Stage.Finished;
                    Debug.Log($"[Client][NetworkAutoStart][{_role}] 自动联机完成，可进行手动联调。");
                    break;
            }
        }

        /// <summary>通过正式 TCP 大厅协议发送请求，不调用服务端内部房间方法。</summary>
        private void SendLobby(LobbySyncRequest request)
        {
            var message = new ClientMessage
            {
                ClientId = _core.GameClient.GetClientId(),
                LobbySync = request
            };
            if (!_core.GameClient.TcpSendMessage(message.ToByteArray()))
                throw new InvalidOperationException("大厅请求发送失败。");
        }

        private void Enter(Stage stage)
        {
            _stage = stage;
            _deadline = Time.realtimeSinceStartupAsDouble + StageTimeout;
            Debug.Log($"[Client][NetworkAutoStart][{_role}] 阶段：{stage}");
        }

        /// <summary>停止驱动并保留现场，退出 Play 时由 GameCore 清理网络资源。</summary>
        private void Fail(string reason)
        {
            _stage = Stage.Finished;
            Debug.LogError($"[Client][NetworkAutoStart][{_role}] 启动失败：{reason}");
        }
    }
}
#endif
