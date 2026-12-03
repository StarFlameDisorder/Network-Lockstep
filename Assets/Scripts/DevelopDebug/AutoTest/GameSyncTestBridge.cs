#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using FrameSync;

namespace DevelopDebug
{
    /// <summary>编辑器测试桥；提供发送前接管与执行后观察，不包含用例或协调逻辑。</summary>
    public sealed class GameSyncTestBridge
    {
        private InputLease _inputLease;

        /// <summary>完整世界帧执行后通知；输入集合仅供同步读取，订阅者不得修改。</summary>
        public event Action<ulong, uint, IReadOnlyDictionary<string, FrameInput>> TestFrameExecuted;

        /// <summary>独占注册发送前回调；通过连接与管线限流检查后才调用，返回值释放接管。</summary>
        public IDisposable TestAcquireInput(Action<ulong> prepareInput)
        {
            if (prepareInput == null) throw new ArgumentNullException(nameof(prepareInput));
            if (_inputLease != null) throw new InvalidOperationException("已有测试接管本地输入。");
            _inputLease = new InputLease(this, prepareInput);
            return _inputLease;
        }

        internal void PrepareLocalInput(ulong sendSequence) => _inputLease?.Prepare(sendSequence);

        internal void NotifyFrameExecuted(ulong frame, IReadOnlyDictionary<string, FrameInput> inputs,
            IFrameSimulation simulation)
        {
            var observer = TestFrameExecuted;
            if (observer != null) observer(frame, simulation.ComputeHash(), inputs);
        }

        internal void Reset()
        {
            _inputLease?.Dispose();
            TestFrameExecuted = null;
        }

        private sealed class InputLease : IDisposable
        {
            private GameSyncTestBridge _owner;
            private readonly Action<ulong> _prepare;

            public InputLease(GameSyncTestBridge owner, Action<ulong> prepare)
            { _owner = owner; _prepare = prepare; }

            public void Prepare(ulong sendSequence) => _prepare(sendSequence);

            public void Dispose()
            {
                if (_owner == null) return;
                if (ReferenceEquals(_owner._inputLease, this)) _owner._inputLease = null;
                _owner = null;
            }
        }
    }
}
#endif
