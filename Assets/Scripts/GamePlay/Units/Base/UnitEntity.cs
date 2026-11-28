using System;
using System.Collections.Generic;
using Core;
using Framework.FiniteStateMachine;

namespace GamePlay.Units.Base
{
    /// <summary>单位逻辑实体，持有逻辑位置并组合行为状态机与移动能力。</summary>
    public class UnitEntity
    {
        public int Id { get; }
        
        public FixedPointVector3 Position { get; private set; }
        
        public MovementModule MovementModule { get; }
        
        public StateMachine<UnitStateType, FixedPoint> StateMachine { get; }

        public UnitEntity(int id, FixedPointVector3 position)
        {
            Id = id;
            Position = position;
            MovementModule = new(this);
            StateMachine = new UnitStateMachine(this);
            UnitInputController.Instance.OnClickMouse += SetTarget;
        }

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
    }
}
