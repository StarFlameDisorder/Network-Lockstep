using System;

namespace Core
{
    /// <summary>
    /// 确定性定点数学（纯整数运算，禁 float/double）。
    /// </summary>
    /// <remarks>
    /// **本类是 Raw 工具层**：入参与返回值都是原始整数（raw），方法名带 Raw 以示区分；
    /// 需要定点语义请用 <see cref="FixedPoint"/> / <see cref="FixedPointVector3"/>（默认定点进、定点出，取原始值用 GetRawValue）。<br/>
    /// 格式：int32 + 低 <see cref="FixedPoint.FractionBits"/> 位小数（1 单位 = 1024 raw）。<br/>
    /// 越界/除零抛异常，不静默饱和（规则同 FixedPoint）——由模拟主循环统一兜底。<br/>
    /// 距离类返回 raw²（量纲 2^20）：比远近直接比平方，不要开方。
    /// </remarks>
    public static class FixedPointMath
    {
        /// <summary>raw 转浮点。仅调试/表现层使用，模拟逻辑内禁止调用。</summary>
        public static float RawToFloat(int raw) => raw / (float)FixedPoint.One;

        /// <summary>绝对值（raw）。int.MinValue 取反会溢出，抛异常而不是回绕成负数。</summary>
        public static int AbsRaw(int raw)
        {
            if (raw == int.MinValue)
                throw new OverflowException("FixedPointMath.AbsRaw 溢出：raw 为 int.MinValue，取反超出 int32");
            return raw < 0 ? -raw : raw;
        }

        public static int MinRaw(int a, int b) => a < b ? a : b;

        public static int MaxRaw(int a, int b) => a > b ? a : b;

        /// <summary>
        /// 整数平方根：返回 floor(sqrt(value))（无缩放，输入输出都是纯整数，不涉及定点语义）。
        /// </summary>
        /// <remarks>
        /// 用途：value 已经是"raw 的平方"时（量纲 2^20），直接取根就得到 raw 长度。<br/>
        /// 算法：位长初值（保证从上方逼近）+ 固定 6 次牛顿迭代 —— 次数写死而非 while 收敛，
        /// 避免"改一行就悄悄改变结果"，性能也可预期。整数运算跨平台逐位一致。
        /// </remarks>
        public static long Isqrt(long value)
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Isqrt：负数没有实数平方根");
            if (value == 0) return 0;

            // 先数出 value 的二进制有效位数（等价于 64 - LeadingZeroCount），再据此构造迭代初值：
            // r0 = 2^ceil(bitLen/2)，满足 √value < r0 ≤ 2√value —— 从上方逼近且误差最多一倍，
            // 牛顿迭代因此只需固定 6 次就能收敛到 ±1 以内。
            int bitLen = 0;
            for (long t = value; t > 0; t >>= 1) bitLen++;
            long r = 1L << ((bitLen + 1) >> 1);

            for (int i = 0; i < 6; i++)
            {
                long next = (r + value / r) >> 1;
                if (next == r) break; // 整数不动点：已经收敛
                r = next;
            }

            // 整数除法向下取整，迭代会在根的两侧来回跳 1 个单位，最后拉回 floor(sqrt(value))
            // （r ≤ 2^31，(r+1)^2 不溢出 long）
            if (r * r > value) r--;
            else if ((r + 1) * (r + 1) <= value) r++;
            return r;
        }

        /// <summary>
        /// 定点平方根（raw 进、raw 出）：<c>SqrtRaw(4 单位=4096) = 2048</c>。
        /// </summary>
        /// <remarks>
        /// 需先把被开方数放大到 2^20：sqrt(实际值) × 1024 = sqrt(raw × 1024)。
        /// </remarks>
        public static int SqrtRaw(int raw)
        {
            // 负数交给 Isqrt 抛（长度/平方和不可能为负，出现即调用方算错）
            if (raw == 0) return 0;
            return (int)Isqrt((long)raw << FixedPoint.FractionBits);
        }

        /// <summary>
        /// XZ 平面距离平方（返回 raw²，量纲 2^20）。
        /// </summary>
        /// <remarks>
        /// 与 <c>CargoConfig.SqrDistXZ</c> 同口径：结果可直接和"raw 半径²"比较。<br/>
        /// 地图尺度比远近用这一版，不要用 int 版。
        /// </remarks>
        public static long DistanceSquaredRaw(int ax, int az, int bx, int bz)
        {
            long dx = (long)ax - bx;
            long dz = (long)az - bz;
            return dx * dx + dz * dz;
        }

        /// <summary>
        /// XZ 平面距离平方的 int 版：仅限局部判定（单轴 ≤ 约 1448 单位），越界抛异常。
        /// </summary>
        /// <remarks>
        /// 为什么有上界：结果 raw² 要塞回 int32 —— 单轴 1448 单位时 raw²≈2^31 已顶满。
        /// 超过这个范围必须换 long 版，否则会溢出；这里选择抛异常而不是静默截断。
        /// </remarks>
        public static int DistanceSquaredIntRaw(int ax, int az, int bx, int bz)
        {
            long sq = DistanceSquaredRaw(ax, az, bx, bz);
            if (sq > int.MaxValue)
                throw new OverflowException(
                    $"FixedPointMath.DistanceSquaredIntRaw 溢出：raw²={sq} 超出 int32（单轴约 1448 单位上限），改用 DistanceSquaredRaw");
            return (int)sq;
        }
    }
}
