using System.Collections.Generic;
using Core;

namespace FrameSync
{
    /// <summary>
    /// 命令类型：语义化操作命令（区别于原始按键流）。
    /// 扩展新操作（Attack/Build/技能等）时在此增加枚举值 + 对应参数字段。
    /// </summary>
    public enum CommandType
    {
        /// <summary>持续方向移动（键盘直接操纵，调试方便；每帧重发方向）</summary>
        MoveDirection,
        /// <summary>向玩家单位下达定点移动指令</summary>
        MoveTo,
        /// <summary>上下文交互（协作搬运 demo：拾取/放下；无参数，由 Simulate 按位置解析）</summary>
        Interact,
        /// <summary>在本局出生点生成发送者的单位。</summary>
        SpawnUnit,
    }

    /// <summary>
    /// 一条确定性命令：命令类型 + 对应参数。
    /// 由客户端输入层（PlayerController）产生，经服务端广播后由实体 Simulate 确定性执行。
    /// </summary>
    public struct InputCommand
    {
        public CommandType Type;
        /// <summary>MoveDirection 参数：移动方向</summary>
        public FixedPointVector3 MoveDirection;
        /// <summary>MoveTo 参数：定点世界坐标</summary>
        public FixedPointVector3 MoveToTarget;
    }

    /// <summary>
    /// 一帧的玩家输入 = 本帧命令列表（可同时下达多条命令，如移动+攻击）。
    /// 玩家归属与帧号由世界帧缓冲管理，实体只消费本对象。
    /// 空引用表示玩家未参与本帧，空命令列表表示玩家参与但未下达命令。
    /// </summary>
    public class FrameInput
    {
        public List<InputCommand> Commands { get; } = new();
    }
}
