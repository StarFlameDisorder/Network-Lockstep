using Core;

namespace FrameSync
{
    /// <summary>将确定性数据按固定编码混入 32 位 FNV-1a 哈希。</summary>
    internal static class WorldStateHash
    {
        /// <summary>固定小端字节顺序，与宿主字节序和 checked 编译选项无关。</summary>
        internal static void MixInt(ref uint hash, int value)
        {
            unchecked
            {
                uint bits = (uint)value;
                for (int shift = 0; shift < 32; shift += 8)
                    MixByte(ref hash, (byte)(bits >> shift));
            }
        }

        /// <summary>长度前缀 + UTF-16 小端码元；保留字符串边界，null 与空串有不同编码。</summary>
        internal static void MixString(ref uint hash, string value)
        {
            MixInt(ref hash, value == null ? -1 : value.Length);
            if (value == null) return;
            foreach (char codeUnit in value)
            {
                MixByte(ref hash, unchecked((byte)codeUnit));
                MixByte(ref hash, (byte)(codeUnit >> 8));
            }
        }

        internal static void MixVector(ref uint hash, FixedPointVector3 value)
        {
            MixInt(ref hash, value.GetRawX());
            MixInt(ref hash, value.GetRawY());
            MixInt(ref hash, value.GetRawZ());
        }

        private static void MixByte(ref uint hash, byte value)
        {
            hash = unchecked((hash ^ value) * 16777619u);
        }
    }
}
