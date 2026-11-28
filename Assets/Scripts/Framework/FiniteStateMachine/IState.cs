using System;

namespace Framework.FiniteStateMachine
{
    /// <summary>
    /// 状态接口
    /// </summary>
    /// <typeparam name="TEnum">状态标识的枚举类型</typeparam>
    /// <typeparam name="TNumber">时间增量的数值类型</typeparam>
    public interface IState<TEnum,TNumber> where TEnum : struct,Enum
    {
        /// <summary>
        /// 状态标识
        /// </summary>
        TEnum State { get; }

        void OnEnter();
        
        void OnUpdate(TNumber deltaTime);
        
        void OnExit();
        
    }
}
