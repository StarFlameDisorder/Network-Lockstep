using System;

namespace Core
{
    /// <summary>基于定点数和定点向量的通用计算工具。</summary>
    public static class FixedPointUtil
    {
        /// <summary>朝目标移动，并返回未使用的移动距离，供同一逻辑帧继续跟随后续路径点。</summary>
        /// <remarks>
        /// 距离按原始整数单位向上取整，分量位移直接以整数比例计算并向零截断。
        /// 分量不足一个原始整数单位时可能不产生位移；未到达目标时不保留本次舍入损失。
        /// </remarks>
        public static FixedPointVector3 MoveTowards(FixedPointVector3 current, FixedPointVector3 target, FixedPoint maxDelta,
            out FixedPoint remainingDelta)
        {
            if (maxDelta.GetRawValue() < 0)
                throw new ArgumentOutOfRangeException(nameof(maxDelta));

            FixedPointVector3 delta = target - current;
            long squared = checked((long)delta.GetRawX() * delta.GetRawX() +
                                   (long)delta.GetRawY() * delta.GetRawY() +
                                   (long)delta.GetRawZ() * delta.GetRawZ());
            long distanceRaw = FixedPointMath.Isqrt(squared);
            if (distanceRaw * distanceRaw < squared)
                distanceRaw++;

            int budgetRaw = maxDelta.GetRawValue();
            if (distanceRaw <= budgetRaw)
            {
                remainingDelta = FixedPoint.FromRawValue(budgetRaw - (int)distanceRaw);
                return target;
            }

            remainingDelta = default;
            return new FixedPointVector3(
                current.X + FixedPoint.FromRawValue((int)((long)delta.GetRawX() * budgetRaw / distanceRaw)),
                current.Y + FixedPoint.FromRawValue((int)((long)delta.GetRawY() * budgetRaw / distanceRaw)),
                current.Z + FixedPoint.FromRawValue((int)((long)delta.GetRawZ() * budgetRaw / distanceRaw)));
        }

    }
}
