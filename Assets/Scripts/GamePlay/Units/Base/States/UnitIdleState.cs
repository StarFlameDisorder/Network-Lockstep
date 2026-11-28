using Core;

namespace GamePlay.Units.Base
{
    public class UnitIdleState : UnitStateBase
    {
        public override UnitStateType State => UnitStateType.Idle;

        public UnitIdleState(UnitStateMachine stateMachine, UnitEntity owner) : base(stateMachine, owner)
        {
        }
        
        public override void OnUpdate(FixedPoint deltaTime)
        {
            
        }
    }
}
