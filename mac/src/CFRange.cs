using System.Runtime.InteropServices;

namespace ClaudePacProxy
{
    /// <summary>
    /// CoreFoundation 的 CFRange 结构（位置与长度，均为 CFIndex）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    public struct CFRange
    {
        /// <summary>
        /// 起始位置
        /// </summary>
        public nint Location;

        /// <summary>
        /// 长度
        /// </summary>
        public nint Length;

        /// <summary>
        /// 构造范围
        /// </summary>
        public CFRange(nint location, nint length)
        {
            Location = location;
            Length = length;
        }
    }
}
