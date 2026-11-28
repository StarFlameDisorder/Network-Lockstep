using System;
using System.Collections.Generic;
using System.Linq;
using Core;
using GamePlay.Units.Base;

namespace FrameSync
{
    /// <summary>
    /// 世界状态哈希：按稳定身份排序，将玩家与物品的确定性数据混合为 32 位 FNV-1a。
    /// 客户端哈希上报/Desync 检测与确定性回归测试共用此实现。
    /// 哈希相同仍可能碰撞，不能替代测试中的逐字段比较；本方法不修改模拟数据。
    /// </summary>
    public static class WorldStateHash
    {
        public static uint Compute(IReadOnlyDictionary<string, PlayerEntity> players, IReadOnlyList<ItemEntity> items)
        {
            uint hash = 2166136261u;
            MixInt(ref hash, 0x31534857); // "WHS1"：固定编码版本，区分后续格式变更。
            MixInt(ref hash, players.Count);
            foreach (var pair in players.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                MixString(ref hash, pair.Key);
                MixString(ref hash, pair.Value.Name);
                MixVector(ref hash, pair.Value.Position);
            }

            MixInt(ref hash, items.Count);
            foreach (var item in items.OrderBy(i => i.Id))
            {
                MixInt(ref hash, item.Id);
                MixVector(ref hash, item.Position);
                MixVector(ref hash, item.SpawnPos);
                MixString(ref hash, item.Owner);
                MixInt(ref hash, item.DeliverCount);
            }
            return hash;
        }

        /// <summary>固定小端字节顺序，与宿主字节序和 checked 编译选项无关。</summary>
        private static void MixInt(ref uint hash, int value)
        {
            unchecked
            {
                uint bits = (uint)value;
                for (int shift = 0; shift < 32; shift += 8)
                    MixByte(ref hash, (byte)(bits >> shift));
            }
        }

        /// <summary>长度前缀 + UTF-16 小端码元；保留字符串边界，null 与空串有不同编码。</summary>
        private static void MixString(ref uint hash, string value)
        {
            MixInt(ref hash, value == null ? -1 : value.Length);
            if (value == null) return;
            foreach (char codeUnit in value)
            {
                MixByte(ref hash, unchecked((byte)codeUnit));
                MixByte(ref hash, (byte)(codeUnit >> 8));
            }
        }

        private static void MixVector(ref uint hash, FixedPointVector3 value)
        {
            MixInt(ref hash, value.GetRawX());
            MixInt(ref hash, value.GetRawY());
            MixInt(ref hash, value.GetRawZ());
        }

        private static void MixByte(ref uint hash, byte value)
        {
            hash = unchecked((hash ^ value) * 16777619u);
        }
    }
}
