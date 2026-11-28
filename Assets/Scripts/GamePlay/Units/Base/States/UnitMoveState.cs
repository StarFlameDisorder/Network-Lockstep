using Core;

namespace GamePlay.Units.Base
{
    public class UnitMoveState : UnitStateBase
    {
        public override UnitStateType State => UnitStateType.Moving;

        public UnitMoveState(UnitStateMachine stateMachine, UnitEntity owner) : base(stateMachine, owner)
        {
        }

        public override void OnUpdate(FixedPoint deltaTime)
        {
            if (Owner.MovementModule.Step(deltaTime))
            {
                StateMachine.ChangeState(UnitStateType.Idle);
            }
        }
    }
}
