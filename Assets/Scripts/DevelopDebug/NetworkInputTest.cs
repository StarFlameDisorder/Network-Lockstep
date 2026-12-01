#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Core;
using FrameSync;
using GamePlay.Units.Base;
using Network.Client;
using Unity.Multiplayer.PlayMode;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>双编辑器预设移动驱动。通过正式输入接口执行操作，并比较完整世界帧的哈希。</summary>
    public sealed class NetworkInputTest : MonoBehaviour
    {
        [Serializable] private sealed class Request { public string run, host, client; public bool cancelled; }
        [Serializable] private sealed class Record
        {
            public string session, run, phase, error;
            public long heartbeat;
            public bool ready;
            public ulong frame;
            public ulong doneFrame, checkedStart, checkedEnd;
            public bool hashVerified;
            public List<FrameHashSample> hashes = new();
        }
        private GameCore _core;
        private string _role, _session, _seenRun;
        private Record _own = new();
        private Record _peer;
        private double _nextPoll, _deadline;
        private ulong _stageStartFrame;
        private ulong _previousFrame;
        private bool _requestPending;
        private const int MaxHashSamples = 4096;
        private string _captureError, _peerSession;
        private readonly List<PlayerController> _disabled = new();
        private string Folder
        {
            get
            {
                var root = Directory.GetParent(Application.dataPath);
                if (root.Parent?.Name == "VP" && root.Parent.Parent?.Name == "Library") root = root.Parent.Parent.Parent;
                return Path.Combine(root.FullName, "UserSettings", "NetworkInputTest");
            }
        }
        private bool Active => !string.IsNullOrEmpty(_own.run) && _own.phase != "PASS"
            && _own.phase != "FAIL" && _own.phase != "CANCELLED";

        /// <summary>面板使用已缓存的另一端记录判断能否发起测试，不在绘制时读取协调文件。</summary>
        public bool CanRun => _role == "Host" && !Active && !_requestPending && Ready()
            && _peer != null && _peer.ready && Fresh(_peer);
        /// <summary>本端是否有可以取消的测试。</summary>
        public bool CanCancel => Active || _requestPending;
        /// <summary>本端角色、阶段与执行帧，供编辑器面板显示。</summary>
        public string LocalSummary => $"{_role}：{(_requestPending ? "等待启动" : _own.phase ?? "待命")}，执行帧={_own.frame}";
        /// <summary>另一端缓存记录；记录过期时标明失联。</summary>
        public string PeerSummary => _peer == null ? "另一端：尚无记录"
            : $"另一端：{_peer.phase ?? "待命"}，执行帧={_peer.frame}，{(Fresh(_peer) ? "记录有效" : "记录过期")}";
        /// <summary>本端最近一次结束说明。</summary>
        public string Result => _own.error;
        /// <summary>哈希采集数量及已完成比较的区间。</summary>
        public string HashSummary => _own.hashVerified
            ? $"哈希通过：{_own.checkedStart}～{_own.checkedEnd}，共 {_own.checkedEnd - _own.checkedStart + 1} 帧"
            : $"哈希采集：本端 {_own.hashes.Count} 帧，另一端 {_peer?.hashes?.Count ?? 0} 帧";
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var tags = CurrentPlayer.Tags;
            if (tags.Contains("Host") == tags.Contains("Client")) return;
            var core = FindAnyObjectByType<GameCore>();
            if (core == null || core.GameSync == null || FindAnyObjectByType<NetworkInputTest>() != null) return;
            var test = new GameObject("NetworkInputTest").AddComponent<NetworkInputTest>();
            test._core = core;
            test._role = tags.Contains("Host") ? "Host" : "Client";
            test._session = Guid.NewGuid().ToString("N");
            test._own.session = test._session;
            test._seenRun = test.Read<Request>("request")?.run;
        }
        /// <summary>从主端发起一轮测试，绑定两个当前 Play 会话。</summary>
        [MenuItem("Tools/运行时测试/开始双端预设移动")]
        public static void Run()
        {
            var test = FindAnyObjectByType<NetworkInputTest>();
            if (!Application.isPlaying || test == null || test._role != "Host")
            { Debug.LogWarning("[Client][NetworkInputTest] 请在 Host 播放并完成双端联机后启动。"); return; }
            var other = test.Read<Record>("Client");
            if (test.Active || test._requestPending || !test.Ready() || other == null || !other.ready || !Fresh(other))
            { Debug.LogWarning("[Client][NetworkInputTest] 两端尚未就绪或已有测试运行。"); return; }
            test.Write("request", new Request { run = Guid.NewGuid().ToString("N"), host = test._session, client = other.session });
            test._requestPending = true;
            test._nextPoll = 0;
        }

        [MenuItem("Tools/运行时测试/开始双端预设移动", true)]
        private static bool ValidateRun()
        {
            var test = FindAnyObjectByType<NetworkInputTest>();
            return Application.isPlaying && test != null && test.CanRun;
        }

        /// <summary>取消本轮请求；两端发送停止方向并恢复手动输入。</summary>
        [MenuItem("Tools/运行时测试/取消双端输入测试")]
        public static void Cancel()
        {
            var test = FindAnyObjectByType<NetworkInputTest>();
            if (test == null || (!test.Active && !test._requestPending)) return;
            var request = test.Read<Request>("request");
            if (request == null || (test._role == "Host" ? request.host : request.client) != test._session) return;
            request.cancelled = true;
            test.Write("request", request);
            test._seenRun = request.run;
            test._requestPending = false;
            test.CancelLocal();
        }

        [MenuItem("Tools/运行时测试/取消双端输入测试", true)]
        private static bool ValidateCancel()
        {
            var test = FindAnyObjectByType<NetworkInputTest>();
            return Application.isPlaying && test != null && (test.Active || test._requestPending);
        }
        private bool Ready()
        {
            if (_core == null || _core.GameSync.GetStatus() != GameStatus.Started
                || _core.GameClient.State != GameClient.ConnectionState.Connected
                || !_core.GameClient.Room.IsRunning)
                return false;

            var participants = _core.GameClient.Room.ParticipantNames;
            return participants.Count == 2 && participants.Contains("Host") && participants.Contains("Client");
        }
        private static bool Fresh(Record record) => Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - record.heartbeat) < 5000;

        private void Update()
        {
            if (_core == null || Time.realtimeSinceStartupAsDouble < _nextPoll) return;
            _nextPoll = Time.realtimeSinceStartupAsDouble + (Active ? 0.1 : 1);
            try
            {
                var request = Read<Request>("request");
                if (request != null && request.cancelled
                    && (_role == "Host" ? request.host : request.client) == _session)
                {
                    _seenRun = request.run;
                    _requestPending = false;
                    if (Active && _own.run == request.run) CancelLocal();
                }
                if (!Active && request != null && request.run != _seenRun)
                {
                    _seenRun = request.run;
                    _requestPending = false;
                    if ((_role == "Host" ? request.host : request.client) == _session && Ready())
                        Begin(request.run, _role == "Host" ? request.client : request.host);
                }
                var peer = Read<Record>(_role == "Host" ? "Client" : "Host");
                _peer = peer;
                if (Active)
                {
                    if (!Ready()) Finish(false, "连接、游戏或双人世界不再满足运行条件。");
                    else if (_captureError != null) Finish(false, _captureError);
                    else if (Time.realtimeSinceStartupAsDouble > _deadline) Finish(false, "阶段超时：" + _own.phase);
                    else if (peer != null && peer.run == _own.run && peer.session == _peerSession)
                    {
                        if (peer.phase == "FAIL") Finish(false, "另一端失败：" + peer.error);
                        else if (peer.phase == "CANCELLED") CancelLocal();
                        else if (Fresh(peer)) Step(peer);
                    }
                }
                _own.ready = !Active && Ready();
                _own.frame = _core.GameSync.LastExecutedFrameId;
                _own.heartbeat = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Write(_role, _own);
            }
            catch (Exception e) { if (Active) Finish(false, e.ToString()); else Debug.LogError("[Client][NetworkInputTest] " + e); }
        }
        private void Begin(string run, string peerSession)
        {
            _own = new Record { session = _session, run = run };
            _peerSession = peerSession;
            _captureError = null;
            _previousFrame = _core.GameSync.LastExecutedFrameId;
            foreach (var controller in FindObjectsByType<PlayerController>())
                if (controller.enabled) { controller.enabled = false; _disabled.Add(controller); }
            _core.GameSync.WorldFrameExecuted += CaptureHash;
            Move(Vector3.zero);
            Enter("Prepare");
        }

        /// <summary>逐帧回调只记录内存；文件交换由轮询驱动，不影响世界帧执行顺序。</summary>
        private void CaptureHash(ulong frame, uint hash)
        {
            if (_captureError != null) return;
            var samples = _own.hashes;
            if (samples.Count >= MaxHashSamples)
            {
                _captureError = $"哈希采集超过 {MaxHashSamples} 帧上限，测试中止。";
                return;
            }
            if (samples.Count > 0 && frame != samples[samples.Count - 1].frame + 1)
            {
                _captureError = $"哈希采集帧不连续：上一帧={samples[samples.Count - 1].frame}，当前帧={frame}。";
                return;
            }
            samples.Add(new FrameHashSample { frame = frame, hash = hash });
        }

        /// <summary>按本端已执行世界帧推进操作阶段；命令的实际生效帧由正式网络链路决定。</summary>
        private void Step(Record peer)
        {
            if (!Ready())
            {
                Finish(false, "连接、游戏或双人世界不再满足运行条件。");
                return;
            }
            ulong frame = _core.GameSync.LastExecutedFrameId;
            if (frame < _previousFrame)
            {
                Finish(false, "执行帧回退，操作序列中止。");
                return;
            }
            _previousFrame = frame;
            ulong elapsed = frame - _stageStartFrame;
            switch (_own.phase)
            {
                case "Prepare":
                    // 两端均已开始逐帧采集后才注入移动，确保比较区间覆盖完整操作序列。
                    if (_own.hashes.Count == 0 || peer.hashes == null || peer.hashes.Count == 0) return;
                    Move(_role == "Host" ? Vector3.right : Vector3.forward);
                    Enter("Move");
                    break;
                case "Move":
                    if (elapsed < 60) return;
                    Move(_role == "Host" ? Vector3.left : Vector3.back);
                    Enter("Reverse");
                    break;
                case "Reverse":
                    if (elapsed < 60) return;
                    Move(Vector3.zero);
                    Enter("Stop");
                    break;
                case "Stop":
                    if (elapsed < 30) return;
                    _own.doneFrame = frame;
                    Enter("Done");
                    break;
                case "Done":
                    if (peer.doneFrame == 0 || peer.hashes == null || peer.hashes.Count == 0) return;
                    _own.checkedStart = Math.Max(_own.hashes[0].frame, peer.hashes[0].frame);
                    _own.checkedEnd = Math.Max(_own.doneFrame, peer.doneFrame);
                    var result = FrameHashComparison.Compare(_own.checkedStart, _own.checkedEnd,
                        _own.hashes, peer.hashes, out string detail);
                    if (result == FrameHashComparisonResult.Waiting) return;
                    if (result != FrameHashComparisonResult.Equal) { Finish(false, detail); return; }
                    _own.hashVerified = true;
                    _own.error = detail;
                    _core.GameSync.WorldFrameExecuted -= CaptureHash;
                    Enter("Verified");
                    break;
                case "Verified":
                    // 保持手动输入禁用，直到双方都确认同一区间，避免一端提前结束影响另一端采集。
                    if (peer.hashVerified && peer.checkedStart == _own.checkedStart && peer.checkedEnd == _own.checkedEnd)
                        Finish(true, "两端预设移动完成；" + _own.error + "未验证位置预期与重连。");
                    break;
            }
        }
        private void Move(Vector3 direction) => _core.GameSync.EnqueueCommand(new InputCommand { Type = CommandType.MoveDirection, MoveDirection = FixedPointVector3.FromVector3(direction) });
        private void Enter(string phase) { _stageStartFrame = _core.GameSync.LastExecutedFrameId; _own.phase = phase; _deadline = Time.realtimeSinceStartupAsDouble + 60; Debug.Log($"[Client][NetworkInputTest][{_role}] {phase}"); }
        private void Finish(bool pass, string message)
        {
            _own.phase = pass ? "PASS" : "FAIL"; _own.error = message;
            Cleanup();
            if (pass) Debug.Log($"[Client][NetworkInputTest][{_role}] 完成：{message}");
            else Debug.LogError($"[Client][NetworkInputTest][{_role}] FAIL：{message}");
        }

        /// <summary>主动取消单独报告，不作为用例失败。</summary>
        private void CancelLocal()
        {
            _own.phase = "CANCELLED";
            _own.error = "用户取消测试";
            Cleanup();
            Debug.Log($"[Client][NetworkInputTest][{_role}] 已取消，已发送停止方向并恢复手动输入。");
        }
        private void Cleanup()
        {
            if (_core != null)
            {
                _core.GameSync.WorldFrameExecuted -= CaptureHash;
                Move(Vector3.zero);
            }
            foreach (var controller in _disabled) if (controller != null) controller.enabled = true;
            _disabled.Clear();
        }
        private void OnDestroy()
        {
            if (Active) { _own.phase = "FAIL"; _own.error = "实例退出 Play"; Cleanup(); }
            _own.ready = false;
            if (_role != null) try { Write(_role, _own); } catch (IOException) { }
        }
        private T Read<T>(string name) where T : class
        {
            var path = Path.Combine(Folder, name + ".json");
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return JsonUtility.FromJson<T>(reader.ReadToEnd());
            }
            // 另一进程替换记录时路径可能短暂不可用；缺失记录由后续轮询和阶段超时处理。
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            // 文件共享或锁冲突可能随另一进程结束操作而解除，留给下一次轮询重试。
            catch (IOException e) when ((e.HResult & 0xFFFF) == 32 || (e.HResult & 0xFFFF) == 33)
            { return null; }
        }
        private void Write<T>(string name, T value)
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, name + ".json"); var temporary = path + "." + _session + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(value));
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }
    }
}
#endif
