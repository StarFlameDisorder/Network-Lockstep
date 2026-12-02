using System;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>验证同帧比较能识别分歧、缺帧与无效样本，不需要运行游戏。</summary>
    public static class FrameHashComparisonSelfTest
    {
        [MenuItem("Tools/测试（帧哈希比较自检）")]
        public static void RunFromMenu()
        {
            string result = Run();
            if (result.StartsWith("PASS", StringComparison.Ordinal)) Debug.Log("[Client][FrameHashComparisonSelfTest] " + result);
            else Debug.LogError("[Client][FrameHashComparisonSelfTest] " + result);
        }

        /// <summary>运行比较算法的正向与反向检查，返回汇总。</summary>
        public static string Run()
        {
            try
            {
                var full = Samples(10, 11, 12);
                Check("完整区间", 10, 12, full, full, FrameHashComparisonResult.Equal);
                Check("无样本", 10, 12, Array.Empty<FrameHashSample>(), full, FrameHashComparisonResult.Waiting);
                Check("尾帧未到", 10, 12, Samples(10, 11), full, FrameHashComparisonResult.Waiting);
                Check("单端缺中间帧", 10, 12, Samples(10, 12), full, FrameHashComparisonResult.Invalid);
                Check("双方缺同一帧", 10, 12, Samples(10, 12), Samples(10, 12), FrameHashComparisonResult.Invalid);
                Check("起点缺失", 10, 12, Samples(11, 12), full, FrameHashComparisonResult.Invalid);
                Check("重复帧", 10, 12, Samples(10, 11, 11, 12), full, FrameHashComparisonResult.Invalid);
                Check("帧回退", 10, 12, Samples(10, 12, 11), full, FrameHashComparisonResult.Invalid);
                Check("进度不同但区间完整", 10, 12, Samples(9, 10, 11, 12, 13), full, FrameHashComparisonResult.Equal);
                Check("空区间", 12, 10, full, full, FrameHashComparisonResult.Invalid);
                Check("零起点", 0, 12, full, full, FrameHashComparisonResult.Invalid);
                var changed = Samples(10, 11, 12);
                changed[1].hash ^= 1;
                changed[2].hash ^= 1;
                string difference = Check("哈希分歧", 10, 12, full, changed, FrameHashComparisonResult.Different);
                if (!difference.Contains("帧=11")) throw new Exception("未报告首个分歧帧：" + difference);
                Check("帧号不同但哈希相同", 10, 12,
                    new[] { new FrameHashSample { frame = 11, hash = 10 } },
                    new[] { new FrameHashSample { frame = 10, hash = 10 } }, FrameHashComparisonResult.Invalid);
                Check("最大帧号边界", ulong.MaxValue, ulong.MaxValue,
                    Samples(ulong.MaxValue), Samples(ulong.MaxValue), FrameHashComparisonResult.Equal);
                return "PASS 14/14（完整区间、进度差、空样本、缺帧、重复、乱序、首个分歧与边界）。";
            }
            catch (Exception e) { return "FAIL：" + e.Message; }
        }

        private static FrameHashSample[] Samples(params ulong[] frames)
        {
            var samples = new FrameHashSample[frames.Length];
            for (int i = 0; i < frames.Length; i++)
                samples[i] = new FrameHashSample { frame = frames[i], hash = unchecked((uint)frames[i]) };
            return samples;
        }

        private static string Check(string name, ulong start, ulong end, FrameHashSample[] local,
            FrameHashSample[] peer, FrameHashComparisonResult expected)
        {
            var actual = FrameHashComparison.Compare(start, end, local, peer, out string detail);
            if (actual != expected) throw new Exception($"{name}：预期 {expected}，实际 {actual}；{detail}");
            return detail;
        }
    }
}
