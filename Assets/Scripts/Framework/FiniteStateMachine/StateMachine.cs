using System;
using System.Collections.Generic;
using UnityEngine;

namespace Framework.FiniteStateMachine
{
    /// <summary>
    /// 状态机
    /// </summary>
    /// <typeparam name="TEnum">状态标识的枚举类型</typeparam>
    /// <typeparam name="TNumber">时间增量的数值类型，例如 <c>float</c> 或 <c>FixedPoint</c></typeparam>
    /// <remarks>
    /// 切换顺序为旧状态退出、替换当前状态、触发切换事件、新状态进入；首次进入时事件的旧状态为枚举默认值
    /// 切换期间的再次切换请求会被忽略
    /// </remarks>
    public class StateMachine<TEnum,TNumber> where TEnum : struct,Enum
    {
        #region 属性
        private Dictionary<TEnum,IState<TEnum,TNumber>> _states = new ();
        private IState<TEnum,TNumber> _currentState;
        private bool isChangeState = false;
        public TEnum CurrentState => _currentState?.State ?? default(TEnum);
        #endregion
        
        public event Action<TEnum,TEnum> OnStateChange;

        public void RegisterState(IState<TEnum,TNumber> state)
        {
            if (!_states.TryAdd(state.State, state))
            {
                Debug.LogError($"[StateMachine]注册状态失败:{state}");
            }
        }

        public void ChangeState(TEnum state)
        {
            if (isChangeState) return;
            if (!_states.TryGetValue(state, out IState<TEnum, TNumber> nextState))
            {
                Debug.LogError($"[StateMachine]切换状态失败，未找到状态:{state}");
                return;
            }
            if (_currentState==nextState)return;
            isChangeState = true;
            try
            {
                TEnum previousState = CurrentState;
                _currentState?.OnExit();
                _currentState = nextState;
                OnStateChange?.Invoke(previousState, state);
                _currentState.OnEnter();
            }
            finally{
                isChangeState = false;
            }
        }


        public void Update(TNumber deltaTime)
        {
            _currentState?.OnUpdate(deltaTime);
        }
    }
}
