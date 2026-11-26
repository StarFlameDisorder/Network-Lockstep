using System;

namespace Framework.FiniteStateMachine
{
    /// <summary>状态基类</summary>
    /// <typeparam name="TEnum">状态标识的枚举类型</typeparam>
    /// <typeparam name="TNumber">时间增量的数值类型</typeparam>
    public abstract class BaseState<TEnum,TNumber>: IState<TEnum,TNumber> where TEnum : struct,Enum
    {
        public abstract TEnum State { get; }
        
        protected StateMachine<TEnum,TNumber> StateMachine;

        protected BaseState(StateMachine<TEnum, TNumber> stateMachine)
        {
            StateMachine = stateMachine;
        }

        public virtual void OnEnter()
        {
            
        }

        public virtual void OnUpdate(TNumber deltaTime)
        {
            
        }

        public virtual void OnExit()
        {
            
        }
    }
}
