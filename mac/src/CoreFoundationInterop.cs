using System;
using System.Runtime.InteropServices;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS CoreFoundation 与 CFNetwork 的本机接口声明，以及 CFString 与 .NET 字符串的互相转换。
    /// PAC 由系统自带的 CFNetwork 执行（相当于 Windows 版的 WinHTTP），不内嵌 JavaScript 引擎。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class CoreFoundationInterop
    {
        /// <summary>
        /// CoreFoundation 框架路径
        /// </summary>
        private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        /// <summary>
        /// CFNetwork 框架路径
        /// </summary>
        public const string CFNetworkLibrary = "/System/Library/Frameworks/CFNetwork.framework/CFNetwork";

        /// <summary>
        /// CFNumber 类型：32 位有符号整数（kCFNumberSInt32Type）
        /// </summary>
        private const nint NumberTypeSInt32 = 3;

        /// <summary>
        /// 释放 CoreFoundation 对象
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        public static extern void CFRelease(IntPtr cf);

        /// <summary>
        /// 由 UTF-16 字符创建 CFString
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        private static extern IntPtr CFStringCreateWithCharacters(IntPtr allocator, [MarshalAs(UnmanagedType.LPWStr)] string chars, nint numChars);

        /// <summary>
        /// 取得 CFString 的字符数
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        private static extern nint CFStringGetLength(IntPtr str);

        /// <summary>
        /// 复制 CFString 中指定范围的 UTF-16 字符到非托管缓冲区（每个字符 2 字节）
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        private static extern void CFStringGetCharacters(IntPtr str, CFRange range, IntPtr buffer);

        /// <summary>
        /// 由 CFString 创建 CFURL
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        public static extern IntPtr CFURLCreateWithString(IntPtr allocator, IntPtr urlString, IntPtr baseUrl);

        /// <summary>
        /// 取得 CFArray 的元素个数
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        public static extern nint CFArrayGetCount(IntPtr array);

        /// <summary>
        /// 取得 CFArray 中指定位置的元素（不转移所有权）
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        public static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

        /// <summary>
        /// 取得 CFDictionary 中指定键的值（不转移所有权）
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        public static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);

        /// <summary>
        /// 读取 CFNumber 的值
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool CFNumberGetValue(IntPtr number, nint numberType, out int value);

        /// <summary>
        /// 取得 CFError 的描述文字（调用方负责释放）
        /// </summary>
        [DllImport(CoreFoundationLibrary)]
        public static extern IntPtr CFErrorCopyDescription(IntPtr error);

        /// <summary>
        /// 用 PAC 脚本内容为指定地址计算代理列表（同步执行，返回 CFArray，调用方负责释放）
        /// </summary>
        [DllImport(CFNetworkLibrary)]
        public static extern IntPtr CFNetworkCopyProxiesForAutoConfigurationScript(IntPtr proxyAutoConfigurationScript, IntPtr targetUrl, out IntPtr error);

        /// <summary>
        /// 创建 CFString（调用方负责释放）
        /// </summary>
        public static IntPtr CreateString(string value)
        {
            return CFStringCreateWithCharacters(IntPtr.Zero, value, value.Length);
        }

        /// <summary>
        /// 把 CFString 转为 .NET 字符串；指针为空时返回 null
        /// </summary>
        public static string ToManagedString(IntPtr cfString)
        {
            if (cfString == IntPtr.Zero)
            {
                return null;
            }
            nint length = CFStringGetLength(cfString);
            if (length <= 0)
            {
                return string.Empty;
            }
            // UniChar 为 UTF-16，每个字符 2 字节
            IntPtr buffer = Marshal.AllocHGlobal((int)length * 2);
            try
            {
                CFStringGetCharacters(cfString, new CFRange(0, length), buffer);
                return Marshal.PtrToStringUni(buffer, (int)length);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// 读取 CFNumber 中的整数；读取失败时返回 null
        /// </summary>
        public static int? ToInt32(IntPtr cfNumber)
        {
            if (cfNumber == IntPtr.Zero)
            {
                return null;
            }
            // 按 32 位有符号整数读取
            return CFNumberGetValue(cfNumber, NumberTypeSInt32, out int value) ? value : null;
        }

        /// <summary>
        /// 读取框架导出的 CFStringRef 常量（例如 kCFProxyTypeKey）
        /// </summary>
        public static IntPtr ReadConstant(IntPtr library, string symbolName)
        {
            IntPtr address = NativeLibrary.GetExport(library, symbolName);
            return Marshal.ReadIntPtr(address);
        }
    }
}
