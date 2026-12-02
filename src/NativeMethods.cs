using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// Windows 原生接口声明（WinINET、WinHTTP、Kernel32、User32）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    internal static class NativeMethods
    {
        /// <summary>
        /// WinINET 选项：按连接读写代理设置
        /// </summary>
        internal const int INTERNET_OPTION_PER_CONNECTION_OPTION = 75;

        /// <summary>
        /// WinINET 选项：通知系统代理设置已变更
        /// </summary>
        internal const int INTERNET_OPTION_SETTINGS_CHANGED = 39;

        /// <summary>
        /// WinINET 选项：让已打开的程序重新读取代理设置
        /// </summary>
        internal const int INTERNET_OPTION_REFRESH = 37;

        /// <summary>
        /// 代理选项：连接类型标志位
        /// </summary>
        internal const int INTERNET_PER_CONN_FLAGS = 1;

        /// <summary>
        /// 代理选项：手动代理服务器
        /// </summary>
        internal const int INTERNET_PER_CONN_PROXY_SERVER = 2;

        /// <summary>
        /// 代理选项：手动代理的例外列表
        /// </summary>
        internal const int INTERNET_PER_CONN_PROXY_BYPASS = 3;

        /// <summary>
        /// 代理选项：PAC 脚本地址
        /// </summary>
        internal const int INTERNET_PER_CONN_AUTOCONFIG_URL = 4;

        /// <summary>
        /// 代理选项：与设置界面一致的连接类型标志位（Windows 7 及以上）
        /// </summary>
        internal const int INTERNET_PER_CONN_FLAGS_UI = 10;

        /// <summary>
        /// 连接类型标志：直连（Windows 始终带有此标志）
        /// </summary>
        internal const int PROXY_TYPE_DIRECT = 0x1;

        /// <summary>
        /// 连接类型标志：使用手动代理服务器
        /// </summary>
        internal const int PROXY_TYPE_PROXY = 0x2;

        /// <summary>
        /// 连接类型标志：使用设置脚本（PAC）
        /// </summary>
        internal const int PROXY_TYPE_AUTO_PROXY_URL = 0x4;

        /// <summary>
        /// 连接类型标志：自动检测设置（WPAD）
        /// </summary>
        internal const int PROXY_TYPE_AUTO_DETECT = 0x8;

        /// <summary>
        /// WinHTTP 访问类型：不使用代理
        /// </summary>
        internal const int WINHTTP_ACCESS_TYPE_NO_PROXY = 1;

        /// <summary>
        /// WinHTTP 访问类型：使用指定代理
        /// </summary>
        internal const int WINHTTP_ACCESS_TYPE_NAMED_PROXY = 3;

        /// <summary>
        /// WinHTTP 自动代理方式：使用指定的 PAC 脚本地址
        /// </summary>
        internal const int WINHTTP_AUTOPROXY_CONFIG_URL = 0x2;

        /// <summary>
        /// WinHTTP 会话标志：异步模式（WinHttpGetProxyForUrlEx 要求）
        /// </summary>
        internal const int WINHTTP_FLAG_ASYNC = 0x10000000;

        /// <summary>
        /// WinHTTP 回调通知：请求出错
        /// </summary>
        internal const uint WINHTTP_CALLBACK_STATUS_REQUEST_ERROR = 0x00200000;

        /// <summary>
        /// WinHTTP 回调通知：WinHttpGetProxyForUrlEx 执行完成
        /// </summary>
        internal const uint WINHTTP_CALLBACK_STATUS_GETPROXYFORURL_COMPLETE = 0x01000000;

        /// <summary>
        /// 设置回调失败时 WinHttpSetStatusCallback 的返回值
        /// </summary>
        internal static readonly IntPtr WINHTTP_INVALID_STATUS_CALLBACK = new IntPtr(-1);

        /// <summary>
        /// 异步操作已开始、结果稍后经回调通知
        /// </summary>
        internal const int ERROR_IO_PENDING = 997;

        /// <summary>
        /// WinHTTP 错误码：超时
        /// </summary>
        internal const int ERROR_WINHTTP_TIMEOUT = 12002;

        /// <summary>
        /// 代理类型：HTTP 代理（PAC 中的 PROXY、HTTP）
        /// </summary>
        internal const int INTERNET_SCHEME_HTTP = 1;

        /// <summary>
        /// 代理类型：PAC 中的 HTTPS 条目
        /// </summary>
        internal const int INTERNET_SCHEME_HTTPS = 2;

        /// <summary>
        /// 代理类型：SOCKS 代理（较新的 Windows 11 只认得 PAC 中的 SOCKS 写法，SOCKS4、SOCKS5 写法会被 WinHTTP 丢弃）
        /// </summary>
        internal const int INTERNET_SCHEME_SOCKS = 4;

        /// <summary>
        /// WinHTTP 自动检测方式：通过 DHCP 发现 PAC
        /// </summary>
        internal const int WINHTTP_AUTO_DETECT_TYPE_DHCP = 0x1;

        /// <summary>
        /// WinHTTP 自动检测方式：通过 DNS 查询 wpad 主机发现 PAC
        /// </summary>
        internal const int WINHTTP_AUTO_DETECT_TYPE_DNS_A = 0x2;

        /// <summary>
        /// 打开进程时请求的权限：查询有限信息（足以读取可执行文件路径）
        /// </summary>
        internal const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        /// <summary>
        /// 读取 WinINET 选项（按连接的代理设置）
        /// </summary>
        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "InternetQueryOptionW")]
        internal static extern bool InternetQueryOption(IntPtr hInternet, int dwOption, ref InternetPerConnOptionList lpBuffer, ref int lpdwBufferLength);

        /// <summary>
        /// 写入 WinINET 选项（按连接的代理设置）
        /// </summary>
        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "InternetSetOptionW")]
        internal static extern bool InternetSetOption(IntPtr hInternet, int dwOption, ref InternetPerConnOptionList lpBuffer, int dwBufferLength);

        /// <summary>
        /// 写入不带数据的 WinINET 选项（用于发送“设置已变更”通知）
        /// </summary>
        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "InternetSetOptionW")]
        internal static extern bool InternetSetOptionWithoutBuffer(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        /// <summary>
        /// 打开 WinHTTP 会话
        /// </summary>
        [DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr WinHttpOpen(string pszAgentW, int dwAccessType, string pszProxyW, string pszProxyBypassW, int dwFlags);

        /// <summary>
        /// 设置 WinHTTP 会话的超时时间
        /// </summary>
        [DllImport("winhttp.dll", SetLastError = true)]
        internal static extern bool WinHttpSetTimeouts(IntPtr hInternet, int nResolveTimeout, int nConnectTimeout, int nSendTimeout, int nReceiveTimeout);

        /// <summary>
        /// 创建代理查询句柄（供 WinHttpGetProxyForUrlEx 使用，会话须为异步模式）
        /// </summary>
        [DllImport("winhttp.dll")]
        internal static extern int WinHttpCreateProxyResolver(IntPtr hSession, out IntPtr phResolver);

        /// <summary>
        /// 按 PAC 脚本计算指定地址应使用的代理（异步，结果逐条带类型，经 WinHttpGetProxyResult 读取）
        /// </summary>
        [DllImport("winhttp.dll", CharSet = CharSet.Unicode)]
        internal static extern int WinHttpGetProxyForUrlEx(IntPtr hResolver, string pcwszUrl, ref WinHttpAutoProxyOptions pAutoProxyOptions, IntPtr pContext);

        /// <summary>
        /// 读取 WinHttpGetProxyForUrlEx 的结果
        /// </summary>
        [DllImport("winhttp.dll")]
        internal static extern int WinHttpGetProxyResult(IntPtr hResolver, out WinHttpProxyResult pProxyResult);

        /// <summary>
        /// 释放 WinHttpGetProxyResult 返回的结果
        /// </summary>
        [DllImport("winhttp.dll")]
        internal static extern void WinHttpFreeProxyResult(ref WinHttpProxyResult pProxyResult);

        /// <summary>
        /// 设置 WinHTTP 句柄的状态回调
        /// </summary>
        [DllImport("winhttp.dll", SetLastError = true)]
        internal static extern IntPtr WinHttpSetStatusCallback(IntPtr hInternet, WinHttpStatusCallback lpfnInternetCallback, uint dwNotificationFlags, IntPtr dwReserved);

        /// <summary>
        /// 自动检测（WPAD）PAC 脚本地址
        /// </summary>
        [DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool WinHttpDetectAutoProxyConfigUrl(int dwAutoDetectFlags, out IntPtr ppwszAutoConfigUrl);

        /// <summary>
        /// 关闭 WinHTTP 句柄
        /// </summary>
        [DllImport("winhttp.dll", SetLastError = true)]
        internal static extern bool WinHttpCloseHandle(IntPtr hInternet);

        /// <summary>
        /// 释放由系统分配的全局内存（WinINET/WinHTTP 返回的字符串）
        /// </summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr GlobalFree(IntPtr hMem);

        /// <summary>
        /// 打开进程句柄
        /// </summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        /// <summary>
        /// 读取进程可执行文件的完整路径
        /// </summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
        internal static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        /// <summary>
        /// 关闭内核对象句柄
        /// </summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CloseHandle(IntPtr hObject);

        /// <summary>
        /// 销毁图标句柄
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool DestroyIcon(IntPtr hIcon);
    }

    /// <summary>
    /// WinINET 单个代理选项（对应 INTERNET_PER_CONN_OPTION，值为联合体，按 64 位布局）
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct InternetPerConnOption
    {
        /// <summary>
        /// 选项编号
        /// </summary>
        public int dwOption;

        /// <summary>
        /// 选项值：整数值或字符串指针
        /// </summary>
        public IntPtr value;
    }

    /// <summary>
    /// WinINET 代理选项列表（对应 INTERNET_PER_CONN_OPTION_LIST）
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct InternetPerConnOptionList
    {
        /// <summary>
        /// 结构体大小
        /// </summary>
        public int dwSize;

        /// <summary>
        /// 连接名称，空指针表示局域网设置
        /// </summary>
        public IntPtr pszConnection;

        /// <summary>
        /// 选项个数
        /// </summary>
        public int dwOptionCount;

        /// <summary>
        /// 出错的选项序号
        /// </summary>
        public int dwOptionError;

        /// <summary>
        /// 选项数组指针
        /// </summary>
        public IntPtr pOptions;
    }

    /// <summary>
    /// WinHTTP 自动代理参数（对应 WINHTTP_AUTOPROXY_OPTIONS）
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WinHttpAutoProxyOptions
    {
        /// <summary>
        /// 自动代理方式
        /// </summary>
        public int dwFlags;

        /// <summary>
        /// 自动检测方式
        /// </summary>
        public int dwAutoDetectFlags;

        /// <summary>
        /// PAC 脚本地址
        /// </summary>
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszAutoConfigUrl;

        /// <summary>
        /// 保留字段
        /// </summary>
        public IntPtr lpvReserved;

        /// <summary>
        /// 保留字段
        /// </summary>
        public int dwReserved;

        /// <summary>
        /// 下载 PAC 遇到认证时是否自动使用当前用户凭据
        /// </summary>
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAutoLogonIfChallenged;
    }

    /// <summary>
    /// WinHTTP 状态回调（对应 WINHTTP_STATUS_CALLBACK）
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate void WinHttpStatusCallback(IntPtr hInternet, IntPtr dwContext, uint dwInternetStatus, IntPtr lpvStatusInformation, uint dwStatusInformationLength);

    /// <summary>
    /// WinHttpGetProxyForUrlEx 的结果（对应 WINHTTP_PROXY_RESULT）
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WinHttpProxyResult
    {
        /// <summary>
        /// 条目个数
        /// </summary>
        public int cEntries;

        /// <summary>
        /// 条目数组指针
        /// </summary>
        public IntPtr pEntries;
    }

    /// <summary>
    /// WinHttpGetProxyForUrlEx 结果中的一个条目（对应 WINHTTP_PROXY_RESULT_ENTRY）
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WinHttpProxyResultEntry
    {
        /// <summary>
        /// 是否经代理；为 false 时表示直连
        /// </summary>
        [MarshalAs(UnmanagedType.Bool)]
        public bool fProxy;

        /// <summary>
        /// 是否属于例外地址
        /// </summary>
        [MarshalAs(UnmanagedType.Bool)]
        public bool fBypass;

        /// <summary>
        /// 代理类型（INTERNET_SCHEME_*）
        /// </summary>
        public int ProxyScheme;

        /// <summary>
        /// 代理主机名字符串指针
        /// </summary>
        public IntPtr pwszProxy;

        /// <summary>
        /// 代理端口
        /// </summary>
        public ushort ProxyPort;
    }

    /// <summary>
    /// 异步请求出错时回调携带的信息（对应 WINHTTP_ASYNC_RESULT）
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WinHttpAsyncResult
    {
        /// <summary>
        /// 出错的接口编号
        /// </summary>
        public IntPtr dwResult;

        /// <summary>
        /// 错误码
        /// </summary>
        public int dwError;
    }
}
