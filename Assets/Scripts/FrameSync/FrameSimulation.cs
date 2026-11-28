using System;
using System.Collections.Generic;
using System.Linq;
using GamePlay.Units.Base;

namespace FrameSync
{
    /// <summary>单个世界帧的确定性模拟，由客户端和回归测试共用。</summary>
    public static class FrameSimulation
    {
        /// <summary>
        /// 执行单个世界帧，按玩家名 Ordinal 顺序处理命令。
        /// 未参与本帧的玩家收到空引用，保持原位。
        /// </summary>
        /// <param name="players">玩家实体表</param>
        /// <param name="inputs">本帧各玩家输入</param>
        /// <param name="items">共享物品世界</param>
        public static void StepFrame(
            IReadOnlyDictionary<string, PlayerEntity> players,
            IReadOnlyDictionary<string, FrameInput> inputs,
            List<ItemEntity> items)
        {
            // Ordinal 排序保证跨端一致。
            foreach (var name in players.Keys.OrderBy(n => n, StringComparer.Ordinal))
            {
                inputs.TryGetValue(name, out var input);
                players[name].Simulate(input, items);
            }
        }
    }
}
