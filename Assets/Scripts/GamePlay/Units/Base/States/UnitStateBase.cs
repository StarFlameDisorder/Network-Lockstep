using Core;
using Framework.FiniteStateMachine;

namespace GamePlay.Units.Base
{
    public abstract class UnitStateBase:StateBase<UnitStateType, FixedPoint>  
    {
        protected UnitEntity Owner;

        public UnitStateBase(UnitStateMachine stateMachine, UnitEntity owner) : base(stateMachine)
        {
            Owner = owner;
        }
    }
}