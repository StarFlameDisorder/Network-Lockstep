using System;
using UnityEngine;

namespace Core
{
    /// <summary>
    /// 定点数（int32 存储 + 低 10 位小数）
    /// </summary>
    /// <remarks>
    /// 存储值 = 实际值 * 1024（1 世界单位 = 1024 raw）<br/>
    /// 精度 1/1024 ≈ 0.00098；范围约 [-2097152, 2097151] 世界单位<br/>
    /// 中间运算一律走 long，结果超出 int32 时**立即抛 OverflowException**——<br/>
    /// 越界一定意味着调用方算错了（坐标失控/参数离谱），静默饱和或环绕会把 bug 藏到运行几十帧之后，
    /// 排查成本远高于当场崩。除零同理抛 DivideByZeroException；<br/>
    /// 兜底由调用方统一负责（模拟主循环/系统层 catch + 记 Error 日志），数值层不做隐性处理。<br/>
    /// 不写成 "Q10.10" 之类记号：各家对小数位含不含符号位约定不同，"int32 + 低 10 位小数"没有歧义。
    /// </remarks>
    public struct FixedPoint
    {
        private int _value;
        /// <summary>小数位数：raw = 实际值 × 2^FractionBits。FixedPointMath 也依赖此常量。</summary>
        public const int FractionBits = 10;

        /// <summary>
        /// 表示 单位1 的原始值 (1024)
        /// </summary>
        public const int One = 1 << FractionBits;

        /// <summary>
        /// long 中间结果 -> int32。越界抛异常。
        /// </summary>
        private static int CheckRange(long value)
        {
            if (value > int.MaxValue)
                throw new OverflowException(
                    $"FixedPoint 上溢：raw={value} 超出 int32 范围（可表示约 ±2097152 世界单位）");
            if (value < int.MinValue)
                throw new OverflowException(
                    $"FixedPoint 下溢：raw={value} 超出 int32 范围（可表示约 ±2097152 世界单位）");
            return (int)value;
        }

        /// <summary>
        /// 浮点转定点。仅供输入层/配置常量使用，模拟逻辑内禁止调用（浮点会破坏确定性）。
        /// </summary>
        public static FixedPoint FromFloat(float value)
        {
            return new FixedPoint(CheckRange((long)Mathf.Round(value * One)));
        }

        public static FixedPoint FromInt(int value)
        {
            return new FixedPoint(CheckRange((long)value << FractionBits));
        }

        /// <summary>
        /// 除法后向下取整为整数（负值向 -∞），用于换算格号、分块索引等"落在第几格"的场景。
        /// </summary>
        /// <remarks>
        /// 等价于 <c>floor(a / b)</c> 的整数值。
        /// 除零抛 <see cref="DivideByZeroException"/>，结果超出 int32 抛 <see cref="OverflowException"/>。
        /// </remarks>
        public static int FloorDiv(FixedPoint a, FixedPoint b)
        {
            if (b._value == 0)
                throw new DivideByZeroException("FixedPoint 除法：除数 raw 为 0");

            long quotient = (long)a._value / b._value;
            long remainder = (long)a._value % b._value;
            // 余数与除数异号处理
            if (remainder != 0 && (remainder < 0) != (b._value < 0))
                quotient--;
            return checked((int)quotient);
        }

        /// <summary>
        /// 从原始数据创建定点数
        /// </summary>
        /// <param name="value">原始整数值（已缩放的值）</param>
        /// <returns>定点数实例</returns>
        /// <warning>
        /// <para>警告：此方法直接操作原始缩放值，绕过正常的浮点/整数转换逻辑。</para>
        /// <para>使用前请确保 value 已经正确缩放（即 value = 实际值 × 1024）。</para>
        /// <para>错误的传入值会破坏定点数的数值语义，导致后续运算错误。</para>
        /// <para>仅在以下场景使用：网络同步、序列化/反序列化、底层数据交换。</para>
        /// </warning>
        public static FixedPoint FromRawValue(int value)
        {
            return new FixedPoint(value);
        }

        /// <summary>
        /// 内部构造：直接写入已校验的 raw 值。
        /// 只允许 CheckRange 之后的调用与 FromRawValue（int 入参天然在 int32 范围内）使用。
        /// </summary>
        private FixedPoint(int value)
        {
            _value = value;
        }

        /// <summary>转为浮点。仅表现层/调试显示使用，模拟逻辑内禁止调用。</summary>
        public float ToFloat()
        {
            return _value / (float)One;
        }

        /// <summary>
        /// 获取原始整数值（已缩放的值）
        /// </summary>
        /// <returns>原始整数值</returns>
        /// <warning>
        /// 警告：返回值是已缩放的值（实际值 × 1024），不是实际的浮点数或整数。
        /// 主要用于网络传输和底层存储。
        /// </warning>
        public int GetRawValue()
        {
            return _value;
        }

        public static FixedPoint operator +(FixedPoint a, FixedPoint b)
        {
            return new FixedPoint(CheckRange((long)a._value + b._value));
        }

        public static FixedPoint operator -(FixedPoint a, FixedPoint b)
        {
            return new FixedPoint(CheckRange((long)a._value - b._value));
        }

        public static FixedPoint operator *(FixedPoint a, FixedPoint b)
        {
            // raw 乘积量纲是 2^20，右移 10 位回到 2^10；乘积最大 2^62，必须用 long
            long value = (long)a._value * b._value;
            return new FixedPoint(CheckRange(value >> FractionBits));
        }

        public static FixedPoint operator /(FixedPoint a, FixedPoint b)
        {
            // 除零抛异常（不返回 0）：返回 0 会让"方向算错"伪装成"这一帧没动"，问题被推迟暴露
            if (b._value == 0)
                throw new DivideByZeroException("FixedPoint 除法：除数 raw 为 0");
            return new FixedPoint(CheckRange(((long)a._value << FractionBits) / b._value));
        }
    }

    /// <summary>
    /// 定点数 Vector3（每个分量 int32 + 低 10 位小数）
    /// </summary>
    /// <remarks>
    /// 存储值 = 实际值 × 1024<br/>
    /// 精度 1/1024 ≈ 0.00098；范围约 [-2097152, 2097151] 每分量<br/>
    /// 中间运算走 long，越界/除零抛异常（规则同 FixedPoint）
    /// </remarks>
    public struct FixedPointVector3
    {
        private FixedPoint _x, _y, _z;

        /// <summary>
        /// 零向量
        /// </summary>
        public static readonly FixedPointVector3 zero = FixedPointVector3.FromVector3(Vector3.zero);

        public FixedPointVector3(FixedPoint x, FixedPoint y, FixedPoint z)
        {
            _x = x;
            _y = y;
            _z = z;
        }

        /// <summary>
        /// 从原始数据创建定点数向量
        /// </summary>
        /// <param name="x">X 分量原始值</param>
        /// <param name="y">Y 分量原始值</param>
        /// <param name="z">Z 分量原始值</param>
        /// <returns>定点数向量实例</returns>
        /// <warning>
        /// <para>警告：此方法直接操作原始缩放值，绕过正常的浮点/整数转换逻辑。</para>
        /// <para>使用前请确保 x, y, z 已经正确缩放（即 value = 实际值 × 1024）。</para>
        /// <para>错误的传入值会破坏定点数的数值语义，导致后续运算错误。</para>
        /// <para>仅在以下场景使用：网络同步、序列化/反序列化、底层数据交换。</para>
        /// </warning>
        public static FixedPointVector3 FromRawValue(int x, int y, int z)
        {
            return new FixedPointVector3(
                FixedPoint.FromRawValue(x),
                FixedPoint.FromRawValue(y),
                FixedPoint.FromRawValue(z)
                );
        }

        /// <summary>
        /// 浮点向量转定点。仅供输入层/配置常量使用，模拟逻辑内禁止调用。
        /// </summary>
        public static FixedPointVector3 FromVector3(Vector3 vec)
        {
            return new FixedPointVector3(
                FixedPoint.FromFloat(vec.x),
                FixedPoint.FromFloat(vec.y),
                FixedPoint.FromFloat(vec.z)
            );
        }

        /// <summary>
        /// 浮点转定点（分量形式）。仅供输入层/配置常量使用，模拟逻辑内禁止调用。
        /// </summary>
        public static FixedPointVector3 FromFloat(float x, float y, float z)
        {
            return new FixedPointVector3(
                FixedPoint.FromFloat(x),
                FixedPoint.FromFloat(y),
                FixedPoint.FromFloat(z)
            );
        }

        /// <summary>转为浮点向量。仅表现层/调试显示使用，模拟逻辑内禁止调用。</summary>
        public Vector3 ToVector3()
        {
            return new Vector3(_x.ToFloat(), _y.ToFloat(), _z.ToFloat());
        }

        /// <summary>X 分量</summary>
        public FixedPoint X => _x;

        /// <summary>Y 分量</summary>
        public FixedPoint Y => _y;

        /// <summary>Z 分量</summary>
        public FixedPoint Z => _z;

        // 获取原始整数值（int 形式，定点数缩放后的值）
        public int GetRawX() => _x.GetRawValue();
        public int GetRawY() => _y.GetRawValue();
        public int GetRawZ() => _z.GetRawValue();

        /// <summary>长度平方（raw²，量纲 2^20）。比远近用这个，不要开方。</summary>
        public long SqrLengthRaw
        {
            get
            {
                long dx = _x.GetRawValue();
                long dy = _y.GetRawValue();
                long dz = _z.GetRawValue();
                return dx * dx + dy * dy + dz * dz;
            }
        }

        /// <summary>长度（定点，非裸 raw；要原始值用 GetRawValue）。坐标异常大导致溢出时抛异常。</summary>
        public FixedPoint Length
        {
            get
            {
                long len = FixedPointMath.Isqrt(SqrLengthRaw);
                if (len > int.MaxValue)
                    throw new OverflowException($"FixedPointVector3.Length 溢出：raw={len}");
                return FixedPoint.FromRawValue((int)len);
            }
        }

        /// <summary>
        /// 点积（返回 FixedPoint，不是裸 raw）：单位向量 · 某向量 = 该向量在这个方向上的投影长度。
        /// 用于判朝向（是否在正前方）、是否已越过路径点。
        /// </summary>
        public FixedPoint Dot(FixedPointVector3 other)
        {
            return _x * other._x + _y * other._y + _z * other._z;
        }

        /// <summary>
        /// 归一化：零向量返回零向量（合法状态：本帧不动，不是异常）；其余情况除零会抛异常。
        /// </summary>
        public FixedPointVector3 Normalized()
        {
            FixedPoint len = Length;
            if (len.GetRawValue() <= 0) return zero;

            return new FixedPointVector3(_x / len, _y / len, _z / len);
        }

        /// <summary>
        /// 朝目标移动，单帧最多 maxDelta（定点）。不跳步、不吸附：统一按"最多走 maxDelta"推进。
        /// </summary>
        /// <remarks>
        /// 用"比例 = maxDelta / 距离"一次除法 + 每分量一次乘法，比"先归一化再乘 maxDelta"少一次舍入。<br/>
        /// 比例上限截到 1.0：剩余距离不足一步时走到目标即止（若允许比例 &gt; 1 会越过目标，下一帧反向 → 来回抖动）。
        /// </remarks>
        public FixedPointVector3 MoveTowards(FixedPointVector3 target, FixedPoint maxDelta)
        {
            long maxRaw = maxDelta.GetRawValue();
            if (maxRaw <= 0) return this;

            FixedPointVector3 delta = target - this;
            long sq = delta.SqrLengthRaw;
            if (sq == 0) return this; // 已在目标上

            long len = FixedPointMath.Isqrt(sq);
            if (len > int.MaxValue)
                throw new OverflowException($"FixedPointVector3.MoveTowards 距离超出 int32：raw={len}");

            FixedPoint ratio = maxDelta / FixedPoint.FromRawValue((int)len);
            if (ratio.GetRawValue() > FixedPoint.One)
                ratio = FixedPoint.FromRawValue(FixedPoint.One); // 本帧最多走完剩余距离

            return this + delta * ratio;
        }

        // 向量加法
        public static FixedPointVector3 operator +(FixedPointVector3 a, FixedPointVector3 b)
        {
            return new FixedPointVector3(a._x + b._x, a._y + b._y, a._z + b._z);
        }

        // 向量减法
        public static FixedPointVector3 operator -(FixedPointVector3 a, FixedPointVector3 b)
        {
            return new FixedPointVector3(a._x - b._x, a._y - b._y, a._z - b._z);
        }

        // 向量与整数乘法（定点标量在内部换算，避免浮点入口）
        public static FixedPointVector3 operator *(FixedPointVector3 vec, int scalar)
        {
            FixedPoint fpScalar = FixedPoint.FromInt(scalar);
            return vec * fpScalar;
        }

        // 整数与向量乘法（交换律）
        public static FixedPointVector3 operator *(int scalar, FixedPointVector3 vec)
        {
            return vec * scalar;
        }

        // 向量与 FixedPoint 标量乘法
        public static FixedPointVector3 operator *(FixedPointVector3 vec, FixedPoint scalar)
        {
            return new FixedPointVector3(vec._x * scalar, vec._y * scalar, vec._z * scalar);
        }

        // FixedPoint 标量与向量乘法（交换律）
        public static FixedPointVector3 operator *(FixedPoint scalar, FixedPointVector3 vec)
        {
            return vec * scalar;
        }

        public static FixedPointVector3 operator /(FixedPointVector3 vec, int scalar)
        {
            if (scalar == 0)
                throw new DivideByZeroException("FixedPointVector3 除法：整数标量为 0");
            return vec / FixedPoint.FromInt(scalar);
        }

        public static FixedPointVector3 operator /(FixedPointVector3 vec, FixedPoint scalar)
        {
            // 除零抛异常（规则同 FixedPoint，不静默返回零向量）
            if (scalar.GetRawValue() == 0)
                throw new DivideByZeroException("FixedPointVector3 除法：标量 raw 为 0");
            FixedPoint one = FixedPoint.FromInt(1);
            FixedPoint inv = one / scalar;
            return new FixedPointVector3(vec._x * inv, vec._y * inv, vec._z * inv);
        }

        // 重写 ToString 便于调试
        public override string ToString()
        {
            return $"({_x.ToFloat():F3}, {_y.ToFloat():F3}, {_z.ToFloat():F3})";
        }
    }
}
