#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace DevelopDebug
{
    /// <summary>完整世界帧执行后的哈希样本。</summary>
    [Serializable]
    public struct FrameHashSample
    {
        public ulong frame;
        public uint hash;
    }

    public enum FrameHashComparisonResult { Waiting, Equal, Different, Invalid }

    /// <summary>比较指定闭区间内的逐帧哈希，不依赖输入序列、Unity 生命周期或记录传输方式。</summary>
    public static class FrameHashComparison
    {
        /// <summary>两端样本须按帧递增；缺少尾部时等待，区间内缺帧、重复或乱序时拒绝通过。</summary>
        public static FrameHashComparisonResult Compare(ulong start, ulong end,
            IReadOnlyList<FrameHashSample> local, IReadOnlyList<FrameHashSample> peer, out string detail)
        {
            detail = "等待双方采集同帧哈希。";
            if (start == 0 || end < start)
            {
                detail = $"无效的比较区间：{start}～{end}。";
                return FrameHashComparisonResult.Invalid;
            }
            if (local == null || peer == null || local.Count == 0 || peer.Count == 0)
                return FrameHashComparisonResult.Waiting;

            if (!Ordered(local) || !Ordered(peer))
            {
                detail = "样本存在重复帧或帧号回退。";
                return FrameHashComparisonResult.Invalid;
            }
            int left = 0, right = 0;
            while (left < local.Count && local[left].frame < start) left++;
            while (right < peer.Count && peer[right].frame < start) right++;
            for (ulong frame = start; ; frame++)
            {
                if (left == local.Count || right == peer.Count)
                {
                    detail = $"等待帧 {frame} 的双方样本，目标区间={start}～{end}。";
                    return FrameHashComparisonResult.Waiting;
                }
                if (local[left].frame != frame || peer[right].frame != frame)
                {
                    detail = $"哈希样本缺帧：需要帧={frame}，本端下一帧={local[left].frame}，另一端下一帧={peer[right].frame}。";
                    return FrameHashComparisonResult.Invalid;
                }
                if (local[left].hash != peer[right].hash)
                {
                    detail = $"首个哈希分歧帧={frame}，本端={local[left].hash:X8}，另一端={peer[right].hash:X8}。";
                    return FrameHashComparisonResult.Different;
                }
                if (frame == end) break;
                left++;
                right++;
            }
            detail = $"同帧哈希一致，区间={start}～{end}，共 {end - start + 1} 帧。";
            return FrameHashComparisonResult.Equal;
        }

        private static bool Ordered(IReadOnlyList<FrameHashSample> samples)
        {
            for (int i = 1; i < samples.Count; i++)
                if (samples[i].frame <= samples[i - 1].frame) return false;
            return true;
        }
    }
}
#endif
