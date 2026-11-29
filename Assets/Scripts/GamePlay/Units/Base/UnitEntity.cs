using System;
using Core;
using Framework;
using Framework.FiniteStateMachine;
using FrameSync;

namespace GamePlay.Units.Base
{
    /// <summary>单位逻辑实体，持有逻辑位置并组合行为状态机与移动能力。</summary>
    public class UnitEntity
    {
        public int Id { get; }
        public int PlayerId {get; private set;}

        public FixedPointVector3 Position { get; private set; }
        
        public MovementModule MovementModule { get; }
        
        public StateMachine<UnitStateType, FixedPoint> StateMachine { get; }

        private readonly UnitManagementSystem _unitManagement;

        #region 创建与移除

        public UnitEntity(FixedPointVector3 position, int playerId)
        {
            _unitManagement = Global.Get<UnitManagementSystem>()
                ?? throw new InvalidOperationException("创建单位前需要注册 UnitManagementSystem。");
            PlayerId = playerId;
            Position = position;
            MovementModule = new(this);
            StateMachine = new UnitStateMachine(this);
            Id = _unitManagement.TryRegister(this);
            if (Id < 0)
                throw new InvalidOperationException("单位注册失败。");
        }

        /// <summary>从创建时的单位管理器移除本单位，可重复调用。</summary>
        public void Remove() => _unitManagement.TryRemove(Id);

        #endregion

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
