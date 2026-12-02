#if UNITY_EDITOR
using System.Linq;
using Core;
using FrameSync;
using Network.Client;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>
    /// 手动触发当前客户端的启动冒烟测试，检查双人房间名单和持续帧推进。
    /// 本端通过不代表另一端通过，也不验证重连或跨端哈希一致性。
    /// </summary>
    public sealed class NetworkStartupTest : MonoBehaviour
    {
        private const ulong RequiredFrames = 30;
        private const double TimeoutSeconds = 15;
        private GameCore _core;
        private ulong _initialFrame;
        private ulong _previousFrame;
        private double _deadline;

        /// <summary>在游戏开始后显式启动测试，不改变连接或玩家输入。</summary>
        [MenuItem("Tools/运行时测试/检查本端帧推进")]
        public static void Run()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[Client][NetworkStartupTest] 请先进入 Play 并完成自动联机。");
                return;
            }
            if (FindAnyObjectByType<NetworkStartupTest>() != null)
            {
                Debug.LogWarning("[Client][NetworkStartupTest] 本端测试正在运行。");
                return;
            }
            var core = FindAnyObjectByType<GameCore>();
            if (core == null || core.GameClient == null || core.GameSync == null
                || !core.GameClient.Room.IsRunning
                || core.GameSync.GetStatus() != GameStatus.Started)
            {
                Debug.LogWarning("[Client][NetworkStartupTest] 游戏尚未开始，请等待联机完成。");
                return;
            }
            var test = new GameObject("NetworkStartupTest").AddComponent<NetworkStartupTest>();
            test._core = core;
            test._initialFrame = core.GameSync.LastExecutedFrameId;
            test._previousFrame = test._initialFrame;
            test._deadline = Time.realtimeSinceStartupAsDouble + TimeoutSeconds;
            Debug.Log($"[Client][NetworkStartupTest] 开始本端帧推进检查，起始帧={test._initialFrame}。");
        }

        private void Update()
        {
            if (_core == null || _core.GameClient.State != GameClient.ConnectionState.Connected
                || !_core.GameClient.Room.IsRunning
                || _core.GameSync.GetStatus() != GameStatus.Started)
            {
                Finish(false, "检查期间连接断开或游戏已结束。");
                return;
            }
            var sync = _core.GameSync;
            var participants = _core.GameClient.Room.ParticipantNames;
            if (participants.Count != 2 || !participants.Contains("Host") || !participants.Contains("Client"))
            {
                Finish(false, "房间名单必须包含且仅包含 Host 和 Client。");
                return;
            }
            ulong frame = sync.LastExecutedFrameId;
            if (frame < _previousFrame)
            {
                Finish(false, "执行帧回退，不能作为连续运行的启动检查。");
                return;
            }
            _previousFrame = frame;
            if (Time.realtimeSinceStartupAsDouble > _deadline)
            {
                Finish(false, $"帧推进超时，起始帧={_initialFrame}，当前帧={frame}。");
                return;
            }
            if (frame - _initialFrame >= RequiredFrames)
                Finish(true, $"本端双人世界推进至少 {RequiredFrames} 帧，当前帧={frame}；未检查跨端哈希与重连。");
        }

        /// <summary>输出本端结果并移除临时驱动，保留正在运行的游戏。</summary>
        private void Finish(bool passed, string reason)
        {
            enabled = false;
            if (passed) Debug.Log($"[Client][NetworkStartupTest] PASS：{reason}");
            else Debug.LogError($"[Client][NetworkStartupTest] FAIL：{reason}");
            Destroy(gameObject);
        }
    }
}
#endif
