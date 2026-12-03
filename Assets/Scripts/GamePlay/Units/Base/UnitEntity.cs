using System;
using Core;
using Framework.FiniteStateMachine;
using FrameSync;

namespace GamePlay.Units.Base
{
    /// <summary>单位逻辑实体，持有逻辑位置并组合行为状态机与移动能力。</summary>
    public class UnitEntity
    {
        public int Id { get; }
        public string PlayerName { get; }

        public FixedPointVector3 Position { get; private set; }
        
        public MovementModule MovementModule { get; }
        
        public StateMachine<UnitStateType, FixedPoint> StateMachine { get; }

        public UnitEntity(int id, string playerName, FixedPointVector3 position)
        {
            Id = id;
            PlayerName = playerName;
            Position = position;
            MovementModule = new(this);
            StateMachine = new UnitStateMachine(this);
        }

        #region 单位指令

        /// <summary>执行单位支持的玩家命令。</summary>
        public void ExecuteCommand(InputCommand command)
        {
            if (command.Type == CommandType.MoveTo)
                SetTarget(command.MoveToTarget);
        }

        #endregion

        #region 移动与模拟

        public void SetTarget(FixedPointVector3 target)
        {
            MovementModule.SetTarget(target);
            StateMachine.ChangeState(UnitStateType.Moving);
        }
        
        public void Update(FixedPoint deltaTime)
        {
            StateMachine.Update(deltaTime);
        }

        /// <summary>由移动模块写入确定性模拟的位置。</summary>
        internal void SetPosition(FixedPointVector3 position)
        {
            Position = position;
        }

        #endregion
    }
}
