using System;
using System.Collections.Generic;
using System.Linq;

namespace FrameSync
{
    /// <summary>
    /// 世界帧缓冲：按服务端帧号暂存完整世界帧，供调度器按序消费。
    /// 记录消费进度，并在缺帧时保留后续帧。
    /// </summary>
    public class FrameBuffer
    {
        readonly SortedDictionary<UInt64, IReadOnlyDictionary<string, FrameInput>> _frames = new();
        /// <summary>下一帧要消费的帧号（框架维护的"执行进度"）</summary>
        UInt64 _nextFrameId = 1;

        /// <summary>缓冲帧数（供追帧/调试面板使用）</summary>
        public int Count => _frames.Count;
        /// <summary>下一帧号（= 上次执行帧号 + 1；快照上报用）</summary>
        public UInt64 NextFrameId => _nextFrameId;
        /// <summary>缓冲中最早的帧号（用于诊断帧缺口；空缓冲返回 0）</summary>
        public UInt64 MinFrameId => _frames.Count > 0 ? _frames.Keys.First() : 0;
        /// <summary>上次执行到的帧号（快照上报恢复点；未执行过返回 0）</summary>
        public UInt64 LastExecutedFrameId => _nextFrameId > 0 ? _nextFrameId - 1 : 0;

        /// <summary>
        /// 写入一帧输入
        /// 容错：重复帧直接忽略（补发与实时广播在极端时序下可能重叠）
        /// </summary>
        public void Push(UInt64 frameId, IReadOnlyDictionary<string, FrameInput> inputs)
        {
            if (frameId >= _nextFrameId && !_frames.ContainsKey(frameId))
                _frames.Add(frameId, inputs);
        }

        /// <summary>读取下一连续世界帧，保留缓冲内容和消费进度。</summary>
        public bool TryPeekNextFrame(out IReadOnlyDictionary<string, FrameInput> inputs)
        {
            return _frames.TryGetValue(_nextFrameId, out inputs);
        }

        /// <summary>移除已执行的下一世界帧，并推进消费进度。</summary>
        /// <exception cref="InvalidOperationException">下一帧尚未入缓冲。</exception>
        public void ConsumeNextFrame()
        {
            if (!_frames.Remove(_nextFrameId))
                throw new InvalidOperationException($"世界帧 {_nextFrameId} 尚未入缓冲。");
            _nextFrameId++;
        }

        /// <summary>清空缓冲，并从快照后的第一帧继续。</summary>
        public void Reset(UInt64 lastExecutedFrameId = 0)
        {
            _frames.Clear();
            _nextFrameId = lastExecutedFrameId + 1;
        }
    }
}
