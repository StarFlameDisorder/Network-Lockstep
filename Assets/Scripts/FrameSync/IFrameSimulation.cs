using System.Collections.Generic;
using GameMessage;

namespace FrameSync
{
    /// <summary>房间玩法的执行入口。帧调度器在开局、消费完整帧及清场时调用。</summary>
    public interface IFrameSimulation
    {
        /// <summary>以开局参与者名单初始化本局世界。</summary>
        void StartRound(IReadOnlyCollection<string> participants);

        /// <summary>执行一个完整世界帧。空命令列表表示玩家参与但没有下令。</summary>
        void StepFrame(ulong frameId, IReadOnlyDictionary<string, FrameInput> inputs);

        /// <summary>读取当前已执行世界的确定性哈希。</summary>
        uint ComputeHash();

        /// <summary>释放本局资源，可在房间结束和子系统销毁时重复调用。</summary>
        void ClearRound();
    }

    /// <summary>支持从运行中的世界恢复的玩法实现此接口。</summary>
    public interface IFrameSnapshot
    {
        /// <summary>将玩法数据写入已设置世界帧号的新快照。</summary>
        void WriteSnapshot(GameSnapshot snapshot);

        /// <summary>从完整快照重建世界，支持尚未开局的客户端。</summary>
        void RestoreSnapshot(GameSnapshot snapshot);
    }
}
