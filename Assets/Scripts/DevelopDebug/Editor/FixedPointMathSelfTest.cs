using System;
using System.Text;
using Core;
using UnityEditor;
using UnityEngine;

namespace DevelopDebug
{
    /// <summary>
    /// 定点数学自检：用可手算的期望值钉死 Sqrt / Isqrt / Normalized / Dot / MoveTowards 的行为。
    /// 只验证实现正确性；跨端一致性由 DeterminismRegressionTest 的双世界比对负责。
    /// 常量约定：1 世界单位 = 1024 raw。
    /// </summary>
    public static class FixedPointMathSelfTest
    {
        [MenuItem("Tools/测试（定点数学自检）")]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        public static string Run()
        {
            var sb = new StringBuilder();
            int total = 0, pass = 0;

            void Check(string name, long actual, long expected)
            {
                total++;
                if (actual == expected) pass++;
                else sb.AppendLine($"  FAIL {name}: 实际={actual} 期望={expected}");
            }

            // Isqrt：floor(sqrt(value))，无缩放
            Check("Isqrt(0)", FixedPointMath.Isqrt(0), 0);
            Check("Isqrt(1)", FixedPointMath.Isqrt(1), 1);
            Check("Isqrt(3)", FixedPointMath.Isqrt(3), 1);
            Check("Isqrt(4)", FixedPointMath.Isqrt(4), 2);
            Check("Isqrt(10^12)", FixedPointMath.Isqrt(1000000000000L), 1000000);
            Check("Isqrt(2^41)", FixedPointMath.Isqrt(1L << 41), 1482910); // floor(2^20.5)

            // Sqrt：raw 进 raw 出
            Check("Sqrt(0)", FixedPointMath.SqrtRaw(0), 0);
            Check("Sqrt(1单位)", FixedPointMath.SqrtRaw(1024), 1024);
            Check("Sqrt(2单位)", FixedPointMath.SqrtRaw(2048), 1448);
            Check("Sqrt(4单位)", FixedPointMath.SqrtRaw(4096), 2048);
            Check("Sqrt(9单位)", FixedPointMath.SqrtRaw(9216), 3072);
            Check("Sqrt(100单位)", FixedPointMath.SqrtRaw(102400), 10240);

            // DistanceSquared（raw²，量纲 2^20）
            Check("DistSq(3单位)", FixedPointMath.DistanceSquaredRaw(0, 0, 3072, 0), 3072L * 3072);
            Check("DistSq(3,4单位)", FixedPointMath.DistanceSquaredRaw(0, 0, 3072, 4096), 3072L * 3072 + 4096L * 4096);
            Check("DistSqInt(3单位)", FixedPointMath.DistanceSquaredIntRaw(0, 0, 3072, 0), 3072L * 3072);

            // 向量长度 / 归一化 / 点积
            var v3 = FixedPointVector3.FromFloat(3f, 0f, 0f);
            Check("SqrLengthRaw(3单位)", v3.SqrLengthRaw, 3072L * 3072);
            Check("Length(3单位)", v3.Length.GetRawValue(), 3072);

            var n = v3.Normalized();
            Check("Normalized.x", n.GetRawX(), 1024);
            Check("Normalized.y", n.GetRawY(), 0);
            Check("Normalized.z", n.GetRawZ(), 0);

            var a = FixedPointVector3.FromFloat(1f, 0f, 0f);
            var b = FixedPointVector3.FromFloat(2f, 0f, 0f);
            Check("Dot", a.Dot(b).GetRawValue(), 2048);

            // MoveTowards：每步 1 单位、目标 10 单位（含"最后一步吸附"）
            var target = FixedPointVector3.FromFloat(10f, 0f, 0f);
            var pos = FixedPointVector3.zero;
            for (int i = 0; i < 12; i++)
                pos = pos.MoveTowards(target, FixedPoint.FromInt(1));
            Check("MoveTowards 到达.x", pos.GetRawX(), 10240);
            Check("MoveTowards 不越界.y", pos.GetRawY(), 0);

            // 越界必须抛（不能静默截断）
            Check("DistSqInt 越界抛异常", Throws(() => FixedPointMath.DistanceSquaredIntRaw(0, 0, int.MaxValue, 0)), 1);
            Check("除零抛异常", Throws(() => { var _ = FixedPoint.FromInt(1) / FixedPoint.FromInt(0); }), 1);
            Check("Isqrt 负数抛异常", Throws(() => FixedPointMath.Isqrt(-1)), 1);
            Check("SqrtRaw 负数抛异常", Throws(() => FixedPointMath.SqrtRaw(-1)), 1);

            string head = pass == total ? "PASS" : "FAIL";
            return $"[定点数学自检] {head} 汇总 {pass}/{total}\n{sb}";
        }

        /// <summary>执行 action，抛异常返回 1，正常返回 0。</summary>
        private static int Throws(Action action)
        {
            try { action(); return 0; }
            catch (Exception) { return 1; }
        }
    }
}
