using System;
using System.Collections.Generic;
using System.Linq;
using static FrameSync.WorldStateHash;
using GamePlay.Units.Base;

namespace GamePlay.Demo
{
    /// <summary>
    /// 世界状态哈希：按稳定身份排序，将玩家与物品的确定性数据混合为 32 位 FNV-1a。
    /// 客户端哈希上报/Desync 检测与确定性回归测试共用此实现。
    /// 哈希相同仍可能碰撞，不能替代测试中的逐字段比较；本方法不修改模拟数据。
    /// </summary>
    public static class CargoWorldHash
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

    }
}
