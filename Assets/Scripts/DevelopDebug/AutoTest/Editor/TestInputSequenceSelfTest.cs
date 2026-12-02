using System;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>检查固定输入计划的边界、重复读取与权威帧验收的反向案例。</summary>
    public static class TestInputSequenceSelfTest
    {
        [MenuItem("Tools/测试（固定输入序列自检）")]
        public static void RunFromMenu()
        {
            string result = Run();
            if (result.StartsWith("PASS", StringComparison.Ordinal)) Debug.Log("[Client][TestInputSequenceSelfTest] " + result);
            else Debug.LogError("[Client][TestInputSequenceSelfTest] " + result);
        }

        public static string Run()
        {
            try
            {
                var segments = new[] { new TestInputSegment<int>(60, 1), new TestInputSegment<int>(60, -1), new TestInputSegment<int>(30, 0) };
                var plan = new TestInputSequence<int>(segments);
                segments[0] = new TestInputSegment<int>(1, 99);
                Require(plan.Length == 150, "序列总长度或源数组隔离错误");
                int positive = 0, negative = 0, stopped = 0, displacement = 0;
                for (int i = 0; i < 150; i++)
                {
                    int expected = i < 60 ? 1 : i < 120 ? -1 : 0;
                    Require(plan.GetInput(i) == expected, "阶段边界错误：" + i);
                    Require(plan.GetInput(i) == expected, "重复读取消耗了序列");
                    if (expected > 0) positive++;
                    else if (expected < 0) negative++;
                    else stopped++;
                    displacement += plan.GetInput(i);
                }
                Require(positive == 60 && negative == 60 && stopped == 30 && displacement == 0, "输入数量或往返结果错误");
                ExpectArgument(() => plan.GetInput(-1));
                ExpectArgument(() => plan.GetInput(150));
                ExpectArgument(() => new TestInputSegment<int>(0, 1));
                ExpectArgument(() => new TestInputSequence<int>());

                var normal = Verifier(plan);
                for (int i = 0; i < 150; i++)
                    Require(normal.Observe((ulong)(700 + i), i < 60 ? 1 : i < 120 ? -1 : 0, out _), "有效权威序列被拒绝");
                Require(normal.Complete && normal.StartFrame == 700 && normal.EndFrame == 849, "权威序列区间错误");
                Require(!normal.Observe(850, 0, out _), "额外输入被当作序列内容接受");

                var earlyReverse = Verifier(plan);
                for (int i = 0; i < 59; i++) Require(earlyReverse.Observe((ulong)i + 1, 1, out _), "正向前缀被拒绝");
                Require(!earlyReverse.Observe(60, -1, out _), "少一帧正向未被检测");
                var lateReverse = Verifier(plan);
                for (int i = 0; i < 60; i++) Require(lateReverse.Observe((ulong)i + 1, 1, out _), "正向前缀被拒绝");
                Require(!lateReverse.Observe(61, 1, out _), "多一帧正向未被检测");
                var gap = Verifier(plan);
                Require(gap.Observe(10, 1, out _) && !gap.Observe(12, 1, out _), "缺帧未被检测");
                var duplicate = Verifier(plan);
                Require(duplicate.Observe(10, 1, out _) && !duplicate.Observe(10, 1, out _), "重复帧未被检测");
                var wrong = Verifier(plan);
                Require(!wrong.Observe(1, -1, out _), "错误首方向未被检测");
                var unfinished = Verifier(plan);
                for (int i = 0; i < 149; i++) Require(unfinished.Observe((ulong)i + 1, i < 60 ? 1 : i < 120 ? -1 : 0, out _), "有效前缀被拒绝");
                Require(!unfinished.Complete, "未满停止帧数被判为完成");

                // 通过独占租约检查重复接管与释放，不需要启动网络或修改世界。
                var bridge = new FrameSync.GameSyncTestBridge();
                var lease = bridge.TestAcquireInput(_ => { });
                bool rejected = false;
                try { bridge.TestAcquireInput(_ => { }); } catch (InvalidOperationException) { rejected = true; }
                Require(rejected, "重复接管未被拒绝");
                lease.Dispose();
                lease.Dispose();
                using var nextLease = bridge.TestAcquireInput(_ => { });
                return "PASS（固定 60/60/30、索引边界、重复读取、序列区间、缺帧/重复/错向/未完成拒绝、接管释放）。";
            }
            catch (Exception e) { return "FAIL：" + e; }
        }

        private static TestInputSequenceVerifier<int> Verifier(TestInputSequence<int> plan) => new(plan, (a, b) => a == b);
        private static void Require(bool condition, string detail) { if (!condition) throw new Exception(detail); }
        private static void ExpectArgument(Action action)
        {
            try { action(); } catch (ArgumentException) { return; }
            throw new Exception("无效的序列或索引未被拒绝");
        }
    }
}
