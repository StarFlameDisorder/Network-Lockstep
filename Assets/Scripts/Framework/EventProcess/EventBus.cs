using System;
using System.Collections.Generic;

namespace EventProcess
{
    /// <summary>
    /// 事件类
    /// </summary>
    public interface IEvent
    {
        string Hash { get; }
    }
    
    public static class EventBus
    {
        private static readonly EventHub _hub = new EventHub();

        public static SType Get<SType>() where SType : IEvent, new() {
            return _hub.Get<SType>();
        }

        /// <summary>
        /// 清空事件中心（编辑器关闭 Domain Reload / 快速进入播放模式时必需）：
        /// 静态的 _hub 会跨 Play Mode 残留，其中事件实例挂着上一次会话的监听器
        /// （委托可能指向已销毁对象），不清空会在下次触发时调用到失效回调。
        /// 由 Core.StaticStateReset 集中入口统一调用。
        /// </summary>
        public static void Clear() {
            _hub.Clear();
        }
    }

    /// <summary>
    /// 事件中心
    /// </summary>
    public class EventHub
    {
        private readonly Dictionary<Type, IEvent> _signals = new Dictionary<Type, IEvent>();

        /// <summary>
        /// 根据类型获取事件
        /// </summary>
        public TSType Get<TSType>() where TSType : IEvent, new() {
            Type signalType = typeof(TSType);

            if (_signals.TryGetValue(signalType, out var @event)) {
                return (TSType) @event;
            }

            return (TSType) Bind(signalType);
        }

        /// <summary>
        /// 手动提供一个事件的哈希，并将其绑定到给定的监听器
        /// </summary> 
        public void AddListenerToHash(string signalHash, Action handler) {
            IEvent @event = GetSignalByHash(signalHash);
            if (@event != null && @event is AEvent) {
                (@event as AEvent).AddListener(handler);
            }
        }
        
        public void RemoveListenerFromHash(string signalHash, Action handler) {
            IEvent @event = GetSignalByHash(signalHash);
            if (@event != null && @event is AEvent) {
                (@event as AEvent).RemoveListener(handler);
            }
        }

        private IEvent Bind(Type signalType) {
            if (_signals.TryGetValue(signalType, out var @event)) {
                UnityEngine.Debug.LogError($"Signal already registered for type {signalType}");
                return @event;
            }

            @event = (IEvent) Activator.CreateInstance(signalType);
            _signals.Add(signalType, @event);
            return @event;
        }

        private IEvent Bind<T>() where T : IEvent, new() {
            return Bind(typeof(T));
        }

        private IEvent GetSignalByHash(string signalHash) {
            foreach (IEvent signal in _signals.Values) {
                if (signal.Hash == signalHash) {
                    return signal;
                }
            }

            return null;
        }

        /// <summary>
        /// 清空事件中心（编辑器关闭 Domain Reload / 快速进入播放模式时必需）：
        /// 本类由静态的 EventBus._hub 持有，会跨 Play Mode 残留；事件实例上挂着上一次会话的
        /// 监听器（委托可能指向已销毁对象），不清空会在下次触发时调用到失效回调。
        /// 由 Core.StaticStateReset 集中入口统一调用。
        /// </summary>
        public void Clear() {
            _signals.Clear();
        }
    }

    /// <summary>
    /// 信号事件的抽象类
    /// </summary>
    public abstract class ABaseEvent : IEvent
    {
        protected string _hash;

        /// <summary>
        /// 本身的哈希值
        /// </summary>
        public string Hash {
            get {
                if (string.IsNullOrEmpty(_hash)) {
                    _hash = this.GetType().ToString();
                }

                return _hash;
            }
        }
    }

    /// <summary>
    /// 事件的具体实现
    /// </summary>
    public abstract class AEvent : ABaseEvent
    {
        private Action _callback;

        /// <summary>
        /// 事件加监听
        /// </summary>
        public void AddListener(Action handler) {
#if UNITY_EDITOR
            UnityEngine.Debug.Assert(
                handler.Method.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute),
                    inherit: false).Length == 0,
                "Adding anonymous delegates as Signal callbacks is not supported (you wouldn't be able to unregister them later).");
#endif
            _callback += handler;
        }

        /// <summary>
        /// 事件的移除监听
        /// </summary>
        public void RemoveListener(Action handler) {
            _callback -= handler;
        }

        /// <summary>
        /// 广播事件
        /// </summary>
        public void Dispatch() {
            if (_callback != null) {
                _callback();
            }
        }
    }

    /// <summary>
    /// 带一个参数的事件
    /// </summary>
    public abstract class AEvent<T> : ABaseEvent
    {
        private Action<T> _callback;

        /// <summary>
        /// 事件加监听
        /// </summary>
        public void AddListener(Action<T> handler) {
#if UNITY_EDITOR
            UnityEngine.Debug.Assert(
                handler.Method.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute),
                    inherit: false).Length == 0,
                "Adding anonymous delegates as Signal callbacks is not supported (you wouldn't be able to unregister them later).");
#endif
            _callback += handler;
        }

        /// <summary>
        /// 移除监听
        /// </summary>
        public void RemoveListener(Action<T> handler) {
            _callback -= handler;
        }

        /// <summary>
        /// 广播事件，带一个参数
        /// </summary>
        public void Dispatch(T arg1) {
            _callback?.Invoke(arg1);
        }
    }

    /// <summary>
    /// 同理，2个参数的事件
    /// </summary>
    public abstract class AEvent<T, U> : ABaseEvent
    {
        private Action<T, U> _callback;
        
        public void AddListener(Action<T, U> handler) {
#if UNITY_EDITOR
            UnityEngine.Debug.Assert(
                handler.Method.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute),
                    inherit: false).Length == 0,
                "Adding anonymous delegates as Signal callbacks is not supported (you wouldn't be able to unregister them later).");
#endif
            _callback += handler;
        }
        
        public void RemoveListener(Action<T, U> handler) {
            _callback -= handler;
        }
        
        public void Dispatch(T arg1, U arg2) {
            if (_callback != null) {
                _callback(arg1, arg2);
            }
        }
    }

    /// <summary>
    /// 同理三个参数的事件
    /// </summary>
    public abstract class AEvent<T, U, V> : ABaseEvent
    {
        private Action<T, U, V> _callback;
        
        public void AddListener(Action<T, U, V> handler) {
#if UNITY_EDITOR
            UnityEngine.Debug.Assert(
                handler.Method.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute),
                    inherit: false).Length == 0,
                "Adding anonymous delegates as Signal callbacks is not supported (you wouldn't be able to unregister them later).");
#endif
            _callback += handler;
        }
        
        public void RemoveListener(Action<T, U, V> handler) {
            _callback -= handler;
        }
        
        public void Dispatch(T arg1, U arg2, V arg3) {
            if (_callback != null) {
                _callback(arg1, arg2, arg3);
            }
        }
    }
}