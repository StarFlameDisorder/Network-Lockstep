using Core;
using Framework.FiniteStateMachine;

namespace GamePlay.Units.Base
{
    public class UnitStateMachine:StateMachine<UnitStateType, FixedPoint>
    {
        #region 属性

        private readonly UnitEntity _owner;

        #endregion

        public UnitStateMachine(UnitEntity owner):base()
        {
            _owner = owner;
            RegisterState(new UnitIdleState(this,owner));
            RegisterState(new UnitMoveState(this,owner));
            ChangeState(UnitStateType.Idle);
        }
        
    }
}