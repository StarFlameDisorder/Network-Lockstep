using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FrameSync;
using GamePlay.Demo;
using GamePlay.Units.Base;
using Core;
using GameMessage;
using LobbyMessage;
using Network.Server;
using SyncMessage;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>
    /// 确定性回归测试：
    /// 1. 脚本化场景——双人冲突裁决/送达/放到地上的确定性语义
    /// 2. fuzz 随机场景——多 seed 随机玩家/物品布局 + 随机指令（含空命令与未参与帧）/多帧
    /// 3. 历史位置基准 + 哈希契约——保留旧基准护栏，并独立验证新算法与字段覆盖
    /// 4. 变异自检（单独菜单）——注入已知分歧，验证测试确实能抓到（防"永远通过"）
    /// 每个场景都在两个独立模拟世界间逐帧断言：全状态位一致 + 世界哈希一致（与线上 Desync 同一实现）。
    /// </summary>
    public static class DeterminismRegressionTest
    {
        #region 配置

        /// <summary>脚本化场景帧数</summary>
        private const int SCRIPTED_FRAMES = 40;

        /// <summary>逐帧哈希明细输出开关（默认关；失败时自动输出分歧帧 + 该帧输入）</summary>
        private const bool VERBOSE = true;

        /// <summary>逻辑帧间隔/速度（与搬运场景一致，保证模拟参数真实）</summary>
        private static readonly FixedPoint FrameSpace = FixedPoint.FromFloat(1f / 30f);
        private static readonly FixedPoint Speed = FixedPoint.FromFloat(10f);

        /// <summary>
        /// 历史 XOR 位置基准：seed=12345, 4玩家6物品1000帧 的终态值 0x00000D7C。
        /// 更换生产哈希不更新这个值，保留原有行为护栏；XOR 本身有盲区，仍需逐字段与语义断言。
        /// </summary>
        private const uint REFERENCE_HASH = 0x00000D7C;
        private const string REFERENCE_INFO = "[fuzz seed=12345 4玩家/6物品/1000帧]";

        private struct FuzzConfig
        {
            public int Seed;
            public int Players;
            public int Items;
            public int Frames;
        }

        /// <summary>fuzz 场景列表（覆盖不同玩家数/物品数/时长）</summary>
        private static readonly FuzzConfig[] FUZZ_CONFIGS =
        {
            new FuzzConfig { Seed = 12345, Players = 4, Items = 6, Frames = 1000 }, // 基准哈希场景
            new FuzzConfig { Seed = 2, Players = 3, Items = 5, Frames = 800 },
            new FuzzConfig { Seed = 3, Players = 4, Items = 4, Frames = 600 },
            new FuzzConfig { Seed = 4, Players = 2, Items = 3, Frames = 500 },
            new FuzzConfig { Seed = 5, Players = 5, Items = 7, Frames = 1200 },
        };

        #endregion

        #region 入口

        [MenuItem("Tools/测试（双世界哈希比对）")]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        [MenuItem("Tools/测试（变异自检）")]
        public static void MutationCheckFromMenu()
        {
            Debug.Log(MutationCheck());
        }

        /// <summary>主入口：脚本化 + fuzz×5 + 历史位置基准 + 哈希契约，返回 PASS/FAIL 汇总</summary>
        public static string Run()
        {
            try { return RunAll(); }
            catch (Exception ex) { return $"FAIL 异常: {ex}"; }
        }

        /// <summary>变异自检入口：注入已知分歧，验证测试确实能抓到</summary>
        public static string MutationCheck()
        {
            try { return MutationCheckInternal(); }
            catch (Exception ex) { return $"FAIL 异常: {ex}"; }
        }

        #endregion

        #region 世界构造

        private class World
        {
            public readonly Dictionary<string, PlayerEntity> Players = new();
            public readonly FrameBuffer Buffer = new();
            public readonly List<ItemEntity> Items = new();
        }

        /// <summary>
        /// 脚本化世界：两玩家（名字 A&lt;B，验证 Ordinal 排序冲突裁决）+ 全部 CargoConfig 物品。
        /// 出生点：Alice (0,-1) 与 Bob (0.5,-0.8) 都在物品0（(0,0)）拾取半径（1.2）内。
        /// reversePlayerOrder=true：反序插入玩家，模拟"跨客户端玩家加入顺序不同"——
        /// 若 StepFrame 的 Ordinal 排序被删，两个世界将按不同字典顺序迭代 → 测试立刻 FAIL。
        /// </summary>
        private static World CreateScriptedWorld(bool reversePlayerOrder = false)
        {
            var w = new World();
            if (reversePlayerOrder)
            {
                w.Players.Add("Bob", new PlayerEntity("Bob", FixedPointVector3.FromFloat(0.5f, 1.2f, -0.8f), FrameSpace, Speed));
                w.Players.Add("Alice", new PlayerEntity("Alice", FixedPointVector3.FromFloat(0f, 1.2f, -1f), FrameSpace, Speed));
            }
            else
            {
                w.Players.Add("Alice", new PlayerEntity("Alice", FixedPointVector3.FromFloat(0f, 1.2f, -1f), FrameSpace, Speed));
                w.Players.Add("Bob", new PlayerEntity("Bob", FixedPointVector3.FromFloat(0.5f, 1.2f, -0.8f), FrameSpace, Speed));
            }
            for (int i = 0; i < CargoConfig.ItemSpawnPos.Length; i++)
                w.Items.Add(new ItemEntity(i, CargoConfig.ItemSpawnPos[i]));
            return w;
        }

        /// <summary>fuzz 世界：随机玩家数/物品布局（固定 seed → 两世界配置必然一致且跨运行可复现）。
        /// reversePlayerOrder=true 时玩家以相反顺序插入字典（坐标仍按名字一致），
        /// 模拟"跨客户端玩家加入顺序不同"——若 StepFrame 的 Ordinal 排序被删，测试立刻 FAIL。</summary>
        private static World CreateFuzzWorld(int seed, int itemCount, int playerCount, bool reversePlayerOrder = false)
        {
            var rng = new System.Random(seed);
            var w = new World();

            // 先固定生成各玩家坐标（顺序固定），再按正向/反向插入字典 → 同名玩家两世界坐标必然一致
            var xs = new float[playerCount];
            var zs = new float[playerCount];
            for (int i = 0; i < playerCount; i++)
            {
                xs[i] = (float)(rng.NextDouble() * 8 - 4);
                zs[i] = (float)(rng.NextDouble() * 8 - 4);
            }
            int start = reversePlayerOrder ? playerCount - 1 : 0;
            int end = reversePlayerOrder ? -1 : playerCount;
            int step = reversePlayerOrder ? -1 : 1;
            for (int i = start; i != end; i += step)
            {
                string name = "P" + i;
                w.Players.Add(name, new PlayerEntity(name, FixedPointVector3.FromFloat(xs[i], 1.2f, zs[i]), FrameSpace, Speed));
            }
            for (int i = 0; i < itemCount; i++)
            {
                float x = (float)(rng.NextDouble() * 8 - 4);
                float z = (float)(rng.NextDouble() * 8 - 4);
                w.Items.Add(new ItemEntity(i, FixedPointVector3.FromFloat(x, 0.5f, z)));
            }
            return w;
        }

        /// <summary>写入一个完整世界帧，并用生产的模拟入口执行。</summary>
        private static void PushAndStep(World world, ulong frameId, IReadOnlyDictionary<string, FrameInput> inputs)
        {
            world.Buffer.Push(frameId, inputs);
            TryStep(world);
        }

        private static bool TryStep(World world)
        {
            if (!world.Buffer.TryPeekNextFrame(out var inputs)) return false;

            CargoDemoSceneManager.SimulateFrame(world.Players, inputs, world.Items);
            world.Buffer.ConsumeNextFrame();
            return true;
        }

        /// <summary>
        /// 逐帧全状态位比较（比哈希更强的确定性断言）：
        /// 旧 XOR 对"携带物与玩家同 XZ"存在抵消盲区；新哈希仍有碰撞可能，保留逐字段比较。
        /// 返回 null = 一致；否则返回首个不一致描述。
        /// </summary>
        private static string CompareState(World a, World b)
        {
            if (a.Players.Count != b.Players.Count) return "玩家数不一致";
            foreach (var kv in a.Players)
            {
                if (!b.Players.TryGetValue(kv.Key, out var other)) return $"缺玩家 {kv.Key}";
                var pa = kv.Value.Position;
                var pb = other.Position;
                if (pa.GetRawX() != pb.GetRawX() || pa.GetRawY() != pb.GetRawY() || pa.GetRawZ() != pb.GetRawZ())
                    return $"玩家 {kv.Key} 位置不一致 {pa} vs {pb}";
            }
            if (a.Items.Count != b.Items.Count) return "物品数不一致";
            for (int i = 0; i < a.Items.Count; i++)
            {
                var ia = a.Items[i];
                var ib = b.Items[i];
                if (ia.Position.GetRawX() != ib.Position.GetRawX()
                    || ia.Position.GetRawY() != ib.Position.GetRawY()
                    || ia.Position.GetRawZ() != ib.Position.GetRawZ())
                    return $"物品{i} 位置不一致";
                if (ia.Owner != ib.Owner) return $"物品{i} 持有者不一致";
                if (ia.DeliverCount != ib.DeliverCount) return $"物品{i} 送达数不一致";
            }
            if (a.Buffer.Count != b.Buffer.Count) return "世界帧缓冲数量不一致";
            if (a.Buffer.LastExecutedFrameId != b.Buffer.LastExecutedFrameId) return "世界帧执行进度不一致";
            return null;
        }

        #endregion

        #region 指令构造

        private static FrameInput Move(float x, float z) =>
            new FrameInput { Commands = { new InputCommand { Type = CommandType.MoveDirection, MoveDirection = FixedPointVector3.FromFloat(x, 0f, z) } } };

        private static FrameInput Interact() =>
            new FrameInput { Commands = { new InputCommand { Type = CommandType.Interact } } };

        private static FrameInput MoveAndInteract() =>
            new FrameInput
            {
                Commands =
                {
                    new InputCommand { Type = CommandType.MoveDirection, MoveDirection = FixedPointVector3.FromFloat(1f, 0f, 0f) },
                    new InputCommand { Type = CommandType.Interact }
                }
            };

        /// <summary>
        /// 脚本化指令序列：
        /// 帧1   双人同帧 Interact → 冲突裁决（Alice 先得物品0）
        /// 帧2-11 Alice 携物品0 向右移动到火车（4,0）附近
        /// 帧12  Alice Interact → 送达（计数1，物品回出生点）
        /// 帧15  Bob Interact → 拾取回生的物品0
        /// 帧16  Bob Interact → 放到地上（远离火车）
        /// </summary>
        private static IReadOnlyDictionary<string, FrameInput> InputsForFrame(int frame)
        {
            var dict = new Dictionary<string, FrameInput> { ["Alice"] = new FrameInput(), ["Bob"] = new FrameInput() };
            switch (frame)
            {
                case 1:
                    dict["Alice"] = Interact();
                    dict["Bob"] = Interact();
                    break;
                case 12:
                    dict["Alice"] = Interact();
                    break;
                case 15:
                case 16:
                    dict["Bob"] = Interact();
                    break;
                default:
                    if (frame >= 2 && frame <= 11) dict["Alice"] = Move(1f, 0f);
                    break;
            }
            return dict;
        }

        /// <summary>
        /// 预生成 fuzz 指令序列（只依赖 seed，不依赖世界状态 → 两世界收到同一份输入）：
        /// 10% null（玩家未参与，原地冻结） / 20% 空命令 / 55% 随机方向移动 / 10% 交互 / 5% 移动+交互同帧。
        /// </summary>
        private static IReadOnlyDictionary<string, FrameInput>[] GenerateFuzzInputs(int seed, int playerCount, int frames)
        {
            var rng = new System.Random(seed);
            var plan = new IReadOnlyDictionary<string, FrameInput>[frames];
            for (int f = 0; f < frames; f++)
            {
                var dict = new Dictionary<string, FrameInput>();
                for (int i = 0; i < playerCount; i++)
                {
                    string name = "P" + i;
                    int roll = rng.Next(100);
                    if (roll < 10) dict[name] = null;                       // 玩家未参与，原地冻结
                    else if (roll < 30) dict[name] = new FrameInput();       // 空命令
                    else if (roll < 85) dict[name] = Move(rng.Next(3) - 1, rng.Next(3) - 1);
                    else if (roll < 95) dict[name] = Interact();
                    else dict[name] = MoveAndInteract();                     // 多命令同帧
                }
                plan[f] = dict;
            }
            return plan;
        }

        /// <summary>失败时输出该帧输入（可复现定位）</summary>
        private static string DescribeInputs(IReadOnlyDictionary<string, FrameInput> inputs)
        {
            if (inputs == null) return "null";
            var sb = new StringBuilder();
            foreach (var kv in inputs.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string desc = kv.Value == null ? "null(冻结)"
                    : kv.Value.Commands.Count == 0 ? "空"
                    : string.Join(",", kv.Value.Commands.Select(c => c.Type.ToString()));
                sb.Append($"{kv.Key}={desc} ");
            }
            return sb.ToString().Trim();
        }

        #endregion

        #region 场景

        /// <summary>脚本化场景：确定性语义验证（冲突/送达/放下）</summary>
        private static string RunScriptedScenario(StringBuilder sb)
        {
            var w1 = CreateScriptedWorld();
            var w2 = CreateScriptedWorld(reversePlayerOrder: true); // 玩家反序插入：验证 Ordinal 排序确实在起作用

            for (int f = 1; f <= SCRIPTED_FRAMES; f++)
            {
                var inputs = InputsForFrame(f);
                PushAndStep(w1, (ulong)f, inputs);
                PushAndStep(w2, (ulong)f, inputs);

                // 断言1：逐帧全状态位一致
                string diff = CompareState(w1, w2);
                if (diff != null)
                    return $"FAIL 帧{f}: 双世界状态不一致 - {diff}\n该帧输入: {DescribeInputs(inputs)}";

                // 断言2：世界哈希一致（与线上 Desync 比对同一实现）
                uint h1 = CargoWorldHash.Compute(w1.Players, w1.Items);
                uint h2 = CargoWorldHash.Compute(w2.Players, w2.Items);
                if (h1 != h2)
                    return $"FAIL 帧{f}: 双世界哈希不一致 w1={h1:X8} w2={h2:X8}\n该帧输入: {DescribeInputs(inputs)}";

                if (VERBOSE) sb.AppendLine($"帧{f}: 哈希一致 {h1:X8}");

                // 关键确定性语义断言
                switch (f)
                {
                    case 1:
                        if (w1.Items[0].Owner != "Alice")
                            return $"FAIL 帧1: 冲突裁决错误（Alice 应先得物品0）实际持有者={w1.Items[0].Owner}";
                        break;
                    case 12:
                        if (w1.Items[0].DeliverCount != 1)
                            return $"FAIL 帧12: 送达计数错误，期望1 实际={w1.Items[0].DeliverCount}";
                        break;
                    case 16:
                    {
                        var expected = FixedPointVector3.FromFloat(0.5f, CargoConfig.ItemGroundY.ToFloat(), -0.8f);
                        var pos = w1.Items[0].Position;
                        if (pos.GetRawX() != expected.GetRawX() || pos.GetRawY() != expected.GetRawY() || pos.GetRawZ() != expected.GetRawZ())
                            return $"FAIL 帧16: 放下位置错误 实际={pos} 期望={expected}";
                        if (w1.Items[0].Owner != "")
                            return $"FAIL 帧16: 放下后应无持有者 实际={w1.Items[0].Owner}";
                        break;
                    }
                }
            }

            // 终态抽查：Alice 确实移动过（携带移动 10 帧，X 应从 0 到约 3.33）
            float aliceX = w1.Players["Alice"].Position.ToVector3().x;
            if (aliceX < 3f || aliceX > 3.5f)
                return $"FAIL 终态: Alice 移动异常 x={aliceX}";

            return "PASS（冲突裁决/送达/放下语义）";
        }

        /// <summary>验证缺帧冻结、补齐追帧、去重，以及不同消费批次的同帧结果。</summary>
        private static string RunCatchupScenario()
        {
            var normal = CreateScriptedWorld();
            var catchup = CreateScriptedWorld(reversePlayerOrder: true);
            var hashes = new Dictionary<ulong, uint>();
            var emptyInputs = new Dictionary<string, FrameInput>();
            for (ulong frameId = 1; frameId <= SCRIPTED_FRAMES; frameId++)
            {
                var inputs = frameId == 3 ? emptyInputs : InputsForFrame((int)frameId);
                PushAndStep(normal, frameId, inputs);
                hashes.Add(frameId, CargoWorldHash.Compute(normal.Players, normal.Items));

                if (frameId != 1)
                    catchup.Buffer.Push(frameId, inputs);
            }

            if (TryStep(catchup) || catchup.Buffer.LastExecutedFrameId != 0 || catchup.Buffer.Count != SCRIPTED_FRAMES - 1)
                return "FAIL 缺失帧未补齐时推进了模拟";

            catchup.Buffer.Push(1, InputsForFrame(1));
            catchup.Buffer.Push(1, emptyInputs);
            if (!catchup.Buffer.TryPeekNextFrame(out _)
                || catchup.Buffer.LastExecutedFrameId != 0 || catchup.Buffer.Count != SCRIPTED_FRAMES)
                return "FAIL 读取世界帧时改变了缓冲或执行进度";

            const ulong batchSize = 3;
            for (ulong firstFrame = 1; firstFrame <= SCRIPTED_FRAMES; firstFrame += batchSize)
            {
                ulong lastFrame = Math.Min(firstFrame + batchSize - 1, (ulong)SCRIPTED_FRAMES);
                for (ulong expectedFrameId = firstFrame; expectedFrameId <= lastFrame; expectedFrameId++)
                {
                    if (!TryStep(catchup)) return $"FAIL 无法执行已补齐的帧{expectedFrameId}";

                    ulong frameId = catchup.Buffer.LastExecutedFrameId;
                    uint hash = CargoWorldHash.Compute(catchup.Players, catchup.Items);
                    if (frameId != expectedFrameId || hash != hashes[expectedFrameId])
                        return $"FAIL 追帧结果分歧：期望帧{expectedFrameId}，实际帧{frameId}，哈希{hash:X8}";
                }
            }

            catchup.Buffer.Push(1, InputsForFrame(1));
            string diff = CompareState(normal, catchup);
            if (diff != null) return $"FAIL {diff}";

            return "PASS（世界帧补齐、去重和追帧同帧哈希）";
        }

        /// <summary>重连补帧结束后，等待首条输入的客户端仍应收到连续世界帧。</summary>
        private static string RunReconnectBroadcastScenario()
        {
            const uint host = 1, originalClient = 2, reconnectedClient = 3;
            const string hostName = "Alice", guestName = "Bob";
            var room = new RoomManager();
            var received = new List<ServerMessage>();
            room.OnSendKcp += (clientId, bytes) =>
            {
                if (clientId == reconnectedClient)
                    received.Add(ServerMessage.Parser.ParseFrom(bytes));
            };

            Join(host, hostName);
            Join(originalClient, guestName);
            room.HandleLobbySync(host, new LobbySyncRequest
            {
                StartRoom = new PlayerStartRoomRequest { Name = hostName }
            });
            QueueInput(host);
            QueueInput(originalClient);
            room.Tick(0.05f);
            var saved = new GameSnapshot
            {
                FrameId = 1,
                PlayerSSs = { new PlayerSnapshotSync { Name = hostName, FrameId = 1 } },
                ObjectSSs = { new ObjectSnapshotSync { ObjectId = 7 } }
            };
            room.ReceiveSnapshot(host, new GameSnapshotMessage { Snapshot = saved });

            room.HandleClientDisconnection(originalClient);
            QueueInput(host);
            room.Tick(0.05f);
            Join(reconnectedClient, guestName);

            // 重连者尚未发送输入，主机继续生成一个世界帧。
            QueueInput(host);
            room.Tick(0.05f);
            if (room.ServerFrameId != 3)
                return $"FAIL 等待重连者输入期间，服务端未推进到帧3，实际={room.ServerFrameId}";
            if (received.Count != 3
                || received[0].GameSnapshotMessage?.Snapshot?.FrameId != 1
                || received[1].GameSnapshotMessage?.Frames?.Players.SingleOrDefault()?.FrameId != 2)
                return $"FAIL 重连者应按序收到快照帧1、补发帧2、实时帧3，实际包数={received.Count}";

            var restored = received[0].GameSnapshotMessage.Snapshot;
            if (restored.ObjectSSs.SingleOrDefault()?.ObjectId != 7
                || restored.PlayerSSs.SingleOrDefault()?.LastFrameId != 1
                || saved.PlayerSSs[0].LastFrameId != 0)
                return "FAIL 快照转发应保留玩法数据，仅在广播副本中对齐玩家恢复帧";

            var liveFrame = received[2].GameSyncMessage;
            if (liveFrame?.FrameId != 3 || liveFrame.Players.SingleOrDefault()?.Name != hostName)
                return "FAIL 等待重连者输入期间，实时帧应仅含主机输入";

            return "PASS（补发结束后实时帧连续，重连者首条输入到达前照常收帧）";

            void Join(uint clientId, string name)
            {
                room.HandleLobbySync(clientId, new LobbySyncRequest
                {
                    JoinRoom = new PlayerJoinRoomRequest { Name = name }
                });
            }

            void QueueInput(uint clientId)
            {
                room.ReceiveGameSync(clientId, new GameSyncMessage { Players = { new PlayerSync() } });
            }
        }

        /// <summary>fuzz 随机场景：两独立世界跑同一随机输入序列，逐帧断言一致</summary>
        private static string RunFuzzScenario(int seed, int playerCount, int itemCount, int frames, out uint finalHash)
        {
            var w1 = CreateFuzzWorld(seed, itemCount, playerCount);
            var w2 = CreateFuzzWorld(seed, itemCount, playerCount, reversePlayerOrder: true); // 反序插入：验证 Ordinal 排序
            var plan = GenerateFuzzInputs(seed, playerCount, frames);
            finalHash = 0;

            for (int f = 0; f < frames; f++)
            {
                var inputs = plan[f];
                PushAndStep(w1, (ulong)(f + 1), inputs); // 帧号从1起，匹配 FrameBuffer 初始 nextFrameId
                PushAndStep(w2, (ulong)(f + 1), inputs);

                string diff = CompareState(w1, w2);
                if (diff != null)
                    return $"FAIL 帧{f}: {diff}\n该帧输入: {DescribeInputs(inputs)}";

                uint h1 = CargoWorldHash.Compute(w1.Players, w1.Items);
                uint h2 = CargoWorldHash.Compute(w2.Players, w2.Items);
                if (h1 != h2)
                    return $"FAIL 帧{f}: 哈希不一致 w1={h1:X8} w2={h2:X8}\n该帧输入: {DescribeInputs(inputs)}";
            }

            finalHash = CargoWorldHash.Compute(w1.Players, w1.Items);
            return $"PASS 终态哈希={finalHash:X8}";
        }

        /// <summary>历史位置基准：保留旧 XOR 值，避免更换生产哈希时顺带接受模拟行为漂移。</summary>
        private static string RunReferenceHashScenario()
        {
            var world = CreateFuzzWorld(12345, 6, 4);
            var plan = GenerateFuzzInputs(12345, 4, 1000);
            for (int f = 0; f < plan.Length; f++)
                PushAndStep(world, (ulong)(f + 1), plan[f]);

            int legacy = 0;
            foreach (var player in world.Players.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var pos = player.Value.Position;
                legacy ^= pos.GetRawX() ^ pos.GetRawY() ^ pos.GetRawZ();
            }
            foreach (var item in world.Items.OrderBy(i => i.Id))
                legacy ^= item.Position.GetRawX() ^ item.Position.GetRawY() ^ item.Position.GetRawZ();
            uint hash = unchecked((uint)legacy);
            return hash == REFERENCE_HASH
                ? $"PASS 历史位置基准一致 {hash:X8}"
                : $"FAIL 历史位置基准漂移 期望={REFERENCE_HASH:X8} 实际={hash:X8}——先检查模拟行为，不因生产哈希更换而更新基准";
        }

        /// <summary>仅用 raw 构造哈希用例，包含在不同文化下排序不同的玩家名。</summary>
        private static World CreateHashWorld(bool reverse = false)
        {
            var world = new World();
            string[] names = { "I", "ı", "ä", "z" };
            for (int index = 0; index < names.Length; index++)
            {
                int i = reverse ? names.Length - index - 1 : index;
                string name = names[i];
                world.Players.Add(name, new PlayerEntity(name,
                    FixedPointVector3.FromRawValue(i * 7 - 10, i, -i), FrameSpace, Speed));
            }
            world.Items.Add(new ItemEntity(2, FixedPointVector3.FromRawValue(-20, 0, 5))
                { Owner = "I", DeliverCount = 3 });
            world.Items.Add(new ItemEntity(9, FixedPointVector3.FromRawValue(8, -3, 12)));
            if (reverse) world.Items.Reverse();
            return world;
        }

        /// <summary>
        /// 验证哈希编码/字段覆盖，不用生产混合函数计算期望值。
        /// 已知向量来自独立按小端整数、UTF-16LE 字节编码计算的 FNV-1a。
        /// 有限用例只能防止已知盲区回归，不能证明 32 位哈希无碰撞。
        /// </summary>
        private static string RunHashContractScenario()
        {
            uint empty = CargoWorldHash.Compute(new Dictionary<string, PlayerEntity>(), new List<ItemEntity>());
            if (empty != 0xA3D4934Eu) return $"FAIL 空世界已知向量 实际={empty:X8}";
            var baseline = CreateHashWorld();
            uint expected = CargoWorldHash.Compute(baseline.Players, baseline.Items);
            if (expected != 0xD9526E3Bu) return $"FAIL 非空世界已知向量 实际={expected:X8}";

            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                foreach (string culture in new[] { "en-US", "tr-TR", "sv-SE" })
                {
                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                    var reversed = CreateHashWorld(reverse: true);
                    if (CargoWorldHash.Compute(reversed.Players, reversed.Items) != expected)
                        return $"FAIL 插入顺序/文化影响哈希 culture={culture}";
                }
            }
            finally { CultureInfo.CurrentCulture = originalCulture; }

            string CheckMutation(string label, Action<World> mutate)
            {
                var changed = CreateHashWorld();
                mutate(changed);
                return CargoWorldHash.Compute(changed.Players, changed.Items) == expected
                    ? $"FAIL 未检出哈希差异：{label}" : null;
            }

            var mutations = new KeyValuePair<string, Action<World>>[]
            {
                new("交换玩家位置（旧 XOR 盲区）", w =>
                {
                    var a = w.Players["I"].Position;
                    var b = w.Players["z"].Position;
                    w.Players["I"] = new PlayerEntity("I", b, FrameSpace, Speed);
                    w.Players["z"] = new PlayerEntity("z", a, FrameSpace, Speed);
                }),
                new("交换物品位置（旧 XOR 盲区）", w =>
                {
                    var pos = w.Items[0].Position;
                    w.Items[0].Position = w.Items[1].Position;
                    w.Items[1].Position = pos;
                }),
                new("玩家字典身份", w =>
                {
                    var player = w.Players["I"];
                    w.Players.Remove("I");
                    w.Players.Add("J", player);
                }),
                new("玩家实体身份", w => w.Players["I"] = new PlayerEntity("J", w.Players["I"].Position, FrameSpace, Speed)),
                new("物品身份", w => w.Items[0] = new ItemEntity(3, w.Items[0].SpawnPos)
                    { Position = w.Items[0].Position, Owner = w.Items[0].Owner, DeliverCount = w.Items[0].DeliverCount }),
                new("物品归属", w => w.Items[0].Owner = "z"),
                new("送达次数", w => w.Items[0].DeliverCount++),
                new("出生位置", w => w.Items[0] = new ItemEntity(2, FixedPointVector3.FromRawValue(-19, 0, 5))
                    { Position = w.Items[0].Position, Owner = w.Items[0].Owner, DeliverCount = w.Items[0].DeliverCount }),
                new("坐标轴互换", w => w.Items[0].Position = FixedPointVector3.FromRawValue(5, 0, -20)),
                new("玩家数量", w => w.Players.Remove("I")),
                new("物品数量", w => w.Items.RemoveAt(0)),
                new("含零码元的字符串", w => w.Items[0].Owner = "I\0"),
            };
            foreach (var mutation in mutations)
            {
                string error = CheckMutation(mutation.Key, mutation.Value);
                if (error != null) return error;
            }
            return $"PASS 已知向量/顺序与文化无关/{mutations.Length}项字段变异";
        }

        #endregion

        #region 主流程

        private static string RunAll()
        {
            var sb = new StringBuilder();
            int pass = 0, total = 0;

            // 1. 脚本化语义场景
            total++;
            string scripted = RunScriptedScenario(sb);
            if (scripted.StartsWith("PASS")) pass++;
            sb.AppendLine($"[脚本化场景] {scripted}");

            // 2. fuzz 随机场景
            foreach (var c in FUZZ_CONFIGS)
            {
                total++;
                string r = RunFuzzScenario(c.Seed, c.Players, c.Items, c.Frames, out _);
                if (r.StartsWith("PASS")) pass++;
                sb.AppendLine($"[fuzz seed={c.Seed} {c.Players}玩家/{c.Items}物品/{c.Frames}帧] {r}");
            }

            // 3. 基准哈希
            total++;
            string reference = RunReferenceHashScenario();
            if (reference.StartsWith("PASS")) pass++;
            sb.AppendLine($"[基准哈希] {reference} {REFERENCE_INFO}");

            // 4. 哈希契约：独立向量、跨文化顺序与字段变异。
            total++;
            string hashContract = RunHashContractScenario();
            if (hashContract.StartsWith("PASS")) pass++;
            sb.AppendLine($"[哈希契约] {hashContract}");

            total++;
            string catchup = RunCatchupScenario();
            if (catchup.StartsWith("PASS")) pass++;
            sb.AppendLine($"[世界帧追帧] {catchup}");

            total++;
            string reconnect = RunReconnectBroadcastScenario();
            if (reconnect.StartsWith("PASS")) pass++;
            sb.AppendLine($"[重连世界帧] {reconnect}");

            return $"{(pass == total ? "PASS" : "FAIL")} 汇总 {pass}/{total} 通过\n" + sb;
        }

        /// <summary>
        /// 变异自检：帧100 时在 w2 注入物品位置偏移（模拟确定性被破坏），
        /// 断言测试能检测到分歧——证明测试不是"永远通过"的摆设。
        /// </summary>
        private static string MutationCheckInternal()
        {
            const int seed = 777, players = 3, items = 4, frames = 300;
            const int INJECT_AT_FRAME = 100;

            var w1 = CreateFuzzWorld(seed, items, players);
            var w2 = CreateFuzzWorld(seed, items, players, reversePlayerOrder: true); // 反序插入：验证 Ordinal 排序
            var plan = GenerateFuzzInputs(seed, players, frames);

            for (int f = 0; f < frames; f++)
            {
                var inputs = plan[f];
                PushAndStep(w1, (ulong)(f + 1), inputs); // 帧号从1起，匹配 FrameBuffer 初始 nextFrameId
                PushAndStep(w2, (ulong)(f + 1), inputs);

                // 注入分歧：w2 物品0 位置偏移 1 原始单位（确定性被破坏的模拟）
                if (f == INJECT_AT_FRAME)
                {
                    var it = w2.Items[0];
                    it.Position = FixedPointVector3.FromRawValue(it.Position.GetRawX() + 1, it.Position.GetRawY(), it.Position.GetRawZ());
                }

                string diff = CompareState(w1, w2);
                if (diff != null)
                    return $"PASS 变异在帧{f}被全状态比较检测到: {diff}";

                uint h1 = CargoWorldHash.Compute(w1.Players, w1.Items);
                uint h2 = CargoWorldHash.Compute(w2.Players, w2.Items);
                if (h1 != h2)
                    return $"PASS 变异在帧{f}被哈希比对检测到: w1={h1:X8} w2={h2:X8}";
            }

            return "FAIL 变异（确定性破坏）未被检测到——测试失明，必须加强断言";
        }

        #endregion
    }
}
