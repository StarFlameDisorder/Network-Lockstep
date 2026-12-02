#if UNITY_EDITOR
using System;

namespace DevelopDebug
{
    /// <summary>一段固定输入及其重复帧数。</summary>
    public readonly struct TestInputSegment<T>
    {
        public int Frames { get; }
        public T Input { get; }

        public TestInputSegment(int frames, T input)
        {
            if (frames <= 0) throw new ArgumentOutOfRangeException(nameof(frames));
            Frames = frames;
            Input = input;
        }
    }

    /// <summary>按输入序列索引取值的固定计划；不依赖网络、模拟帧号或 Unity 调度。</summary>
    public sealed class TestInputSequence<T>
    {
        private readonly TestInputSegment<T>[] _segments;
        public int Length { get; }

        public TestInputSequence(params TestInputSegment<T>[] segments)
        {
            if (segments == null || segments.Length == 0) throw new ArgumentException("输入序列不能为空。", nameof(segments));
            _segments = (TestInputSegment<T>[])segments.Clone();
            int length = 0;
            foreach (var segment in _segments)
            {
                if (segment.Frames <= 0) throw new ArgumentException("每段帧数必须为正。", nameof(segments));
                length = checked(length + segment.Frames);
            }
            Length = length;
        }

        /// <summary>读取从零开始的输入帧；重复读取不消耗序列。</summary>
        public T GetInput(int index)
        {
            if (index < 0 || index >= Length) throw new ArgumentOutOfRangeException(nameof(index));
            foreach (var segment in _segments)
            {
                if (index < segment.Frames) return segment.Input;
                index -= segment.Frames;
            }
            throw new InvalidOperationException("输入序列长度不一致。");
        }
    }

    /// <summary>逐个权威帧核对实际输入；只接受连续帧与计划中对应的值。</summary>
    public sealed class TestInputSequenceVerifier<T>
    {
        private readonly TestInputSequence<T> _sequence;
        private readonly Func<T, T, bool> _equal;
        public int ObservedFrames { get; private set; }
        public ulong StartFrame { get; private set; }
        public ulong EndFrame { get; private set; }
        public bool Started => ObservedFrames > 0;
        public bool Complete => ObservedFrames == _sequence.Length;

        public TestInputSequenceVerifier(TestInputSequence<T> sequence, Func<T, T, bool> equal)
        { _sequence = sequence ?? throw new ArgumentNullException(nameof(sequence)); _equal = equal ?? throw new ArgumentNullException(nameof(equal)); }

        public bool Observe(ulong frame, T input, out string error)
        {
            error = null;
            if (Complete) { error = "已完成的序列收到额外输入。"; return false; }
            if (Started && frame != EndFrame + 1)
            { error = $"权威输入帧不连续：上一帧={EndFrame}，当前帧={frame}。"; return false; }
            if (!_equal(_sequence.GetInput(ObservedFrames), input))
            { error = $"权威输入与计划不符：世界帧={frame}，序列索引={ObservedFrames}。"; return false; }
            if (!Started) StartFrame = frame;
            EndFrame = frame;
            ObservedFrames++;
            return true;
        }
    }
}
#endif
