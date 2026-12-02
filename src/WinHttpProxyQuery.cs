using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 用 WinHttpGetProxyForUrlEx 执行 PAC。与旧接口 WinHttpGetProxyForUrl 相比，结果逐条带类型：
    /// 能区分“PAC 给了 DIRECT”和“PAC 没有给出 WinHTTP 认得的条目”（例如只有 SOCKS5），
    /// 能保留“PROXY a; DIRECT”里的 DIRECT，也能认出经典写法“SOCKS host:port”。
    /// 旧接口会把前两种情况都报告成“不使用代理”，并丢掉列表中的 DIRECT。
    /// 这个接口是异步的：发起查询后等待 WinHTTP 回调通知完成，再读取结果。
    /// 同一个实例同一时间只执行一个查询（调用方持有会话锁）。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    internal class WinHttpProxyQuery : IDisposable
    {
        /// <summary>
        /// 需要的回调通知：查询完成、请求出错
        /// </summary>
        private const uint CallbackFlags = NativeMethods.WINHTTP_CALLBACK_STATUS_GETPROXYFORURL_COMPLETE | NativeMethods.WINHTTP_CALLBACK_STATUS_REQUEST_ERROR;

        /// <summary>
        /// 回调委托（静态保存，防止被垃圾回收后 WinHTTP 调用到已释放的委托）
        /// </summary>
        private static readonly WinHttpStatusCallback Callback = OnStatus;

        /// <summary>
        /// 正在等待回调的查询：键为查询编号（作为回调上下文交给 WinHTTP），值为发起查询的实例
        /// </summary>
        private static readonly ConcurrentDictionary<long, WinHttpProxyQuery> Waiting = new ConcurrentDictionary<long, WinHttpProxyQuery>();

        /// <summary>
        /// 查询编号计数器
        /// </summary>
        private static long nextQueryId;

        /// <summary>
        /// 查询完成（或出错）的信号
        /// </summary>
        private readonly ManualResetEvent completed = new ManualResetEvent(false);

        /// <summary>
        /// 保护当前查询编号与错误码的锁
        /// </summary>
        private readonly object stateLock = new object();

        /// <summary>
        /// 当前查询编号；迟到的旧查询回调与它不一致时忽略
        /// </summary>
        private long currentQueryId;

        /// <summary>
        /// 回调报告的错误码；0 表示成功
        /// </summary>
        private int asyncError;

        /// <summary>
        /// 执行一次 PAC 查询：成功时返回候选路线（可能为空列表，表示 PAC 没有给出 WinHTTP 认得的条目）
        /// </summary>
        /// <param name="session">异步模式的 WinHTTP 会话</param>
        /// <param name="options">自动代理参数（PAC 地址等）</param>
        /// <param name="url">要判定的请求地址</param>
        /// <param name="timeoutMs">等待结果的最长时间</param>
        /// <param name="routes">候选路线</param>
        /// <param name="errorCode">失败时的 WinHTTP 错误码</param>
        public bool Evaluate(IntPtr session, WinHttpAutoProxyOptions options, string url, int timeoutMs, out List<ProxyRoute> routes, out int errorCode)
        {
            routes = null;
            IntPtr resolver;
            errorCode = NativeMethods.WinHttpCreateProxyResolver(session, out resolver);
            if (errorCode != 0)
            {
                return false;
            }
            long queryId = Interlocked.Increment(ref nextQueryId);
            try
            {
                if (NativeMethods.WinHttpSetStatusCallback(resolver, Callback, CallbackFlags, IntPtr.Zero) == NativeMethods.WINHTTP_INVALID_STATUS_CALLBACK)
                {
                    errorCode = Marshal.GetLastWin32Error();
                    return false;
                }
                lock (stateLock)
                {
                    currentQueryId = queryId;
                    asyncError = 0;
                    completed.Reset();
                }
                Waiting[queryId] = this;
                int started = NativeMethods.WinHttpGetProxyForUrlEx(resolver, url, ref options, new IntPtr(queryId));
                // 只有“异步进行中”表示查询已开始，其余返回值都是错误码
                if (started != NativeMethods.ERROR_IO_PENDING)
                {
                    errorCode = started;
                    return false;
                }
                if (!completed.WaitOne(timeoutMs))
                {
                    // WinHTTP 错误码：超时
                    errorCode = NativeMethods.ERROR_WINHTTP_TIMEOUT;
                    return false;
                }
                lock (stateLock)
                {
                    errorCode = asyncError;
                }
                if (errorCode != 0)
                {
                    return false;
                }
                WinHttpProxyResult result;
                errorCode = NativeMethods.WinHttpGetProxyResult(resolver, out result);
                if (errorCode != 0)
                {
                    return false;
                }
                try
                {
                    routes = ParseEntries(result);
                }
                finally
                {
                    NativeMethods.WinHttpFreeProxyResult(ref result);
                }
                return true;
            }
            finally
            {
                WinHttpProxyQuery removed;
                Waiting.TryRemove(queryId, out removed);
                // 关闭句柄会取消仍在进行的查询（例如等待超时）；之后迟到的回调找不到编号，会被忽略
                NativeMethods.WinHttpCloseHandle(resolver);
            }
        }

        /// <summary>
        /// 释放完成信号
        /// </summary>
        public void Dispose()
        {
            completed.Dispose();
        }

        /// <summary>
        /// WinHTTP 回调：查询完成或出错时通知对应的实例（运行在 WinHTTP 的线程上，不能抛出异常）
        /// </summary>
        private static void OnStatus(IntPtr handle, IntPtr context, uint status, IntPtr info, uint infoLength)
        {
            try
            {
                WinHttpProxyQuery query;
                if (!Waiting.TryGetValue(context.ToInt64(), out query))
                {
                    return;
                }
                // 回调通知：查询完成
                if (status == NativeMethods.WINHTTP_CALLBACK_STATUS_GETPROXYFORURL_COMPLETE)
                {
                    query.Complete(context.ToInt64(), 0);
                }
                // 回调通知：请求出错
                else if (status == NativeMethods.WINHTTP_CALLBACK_STATUS_REQUEST_ERROR && info != IntPtr.Zero)
                {
                    WinHttpAsyncResult result = (WinHttpAsyncResult)Marshal.PtrToStructure(info, typeof(WinHttpAsyncResult));
                    query.Complete(context.ToInt64(), result.dwError);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("处理 WinHTTP 回调时发生异常", ex);
            }
        }

        /// <summary>
        /// 记录查询结果并发出完成信号；不是当前查询时忽略
        /// </summary>
        private void Complete(long queryId, int error)
        {
            lock (stateLock)
            {
                if (queryId != currentQueryId)
                {
                    return;
                }
                asyncError = error;
                completed.Set();
            }
        }

        /// <summary>
        /// 把结果条目转成候选路线（去掉重复）；WinHTTP 不认得的条目不会出现在结果里
        /// </summary>
        private static List<ProxyRoute> ParseEntries(WinHttpProxyResult result)
        {
            List<ProxyRoute> routes = new List<ProxyRoute>();
            int entrySize = Marshal.SizeOf(typeof(WinHttpProxyResultEntry));
            for (int i = 0; i < result.cEntries; i++)
            {
                IntPtr pointer = new IntPtr(result.pEntries.ToInt64() + (long)i * entrySize);
                WinHttpProxyResultEntry entry = (WinHttpProxyResultEntry)Marshal.PtrToStructure(pointer, typeof(WinHttpProxyResultEntry));
                ProxyRoute route = ToRoute(entry);
                if (route != null && !ContainsRoute(routes, route))
                {
                    routes.Add(route);
                }
            }
            return routes;
        }

        /// <summary>
        /// 单个条目转成路线：直连、SOCKS 代理或 HTTP 代理；无法识别时返回 null
        /// </summary>
        private static ProxyRoute ToRoute(WinHttpProxyResultEntry entry)
        {
            if (!entry.fProxy)
            {
                return ProxyRoute.Direct();
            }
            string host = Marshal.PtrToStringUni(entry.pwszProxy);
            if (string.IsNullOrWhiteSpace(host))
            {
                return null;
            }
            host = host.Trim();
            int port = entry.ProxyPort;
            switch (entry.ProxyScheme)
            {
                // 代理类型：SOCKS 代理
                case NativeMethods.INTERNET_SCHEME_SOCKS:
                    // 未写端口时按 SOCKS 默认端口
                    return ProxyRoute.Socks(TrimBrackets(StripSocksVersion(host)), port > 0 ? port : AppConstants.DefaultSocksPort);
                // 代理类型：HTTP 代理；PAC 中的 HTTPS 条目沿用旧版本的处理，同样当作 HTTP 代理
                case NativeMethods.INTERNET_SCHEME_HTTP:
                case NativeMethods.INTERNET_SCHEME_HTTPS:
                    // 未写端口时按 HTTP 默认端口
                    return ProxyRoute.Proxy(TrimBrackets(host), port > 0 ? port : AppConstants.DefaultHttpPort);
                default:
                    return null;
            }
        }

        /// <summary>
        /// 去掉混进主机名的 SOCKS 版本号：据第三方测试，部分旧版 Windows（如 Windows 10 22H2）会把 PAC 中
        /// “SOCKS5 h:p”“SOCKS4 h:p”返回成类型为 SOCKS、主机名为“5 h”“4 h”的条目（较新的 Windows 11 直接丢掉这类写法）
        /// </summary>
        private static string StripSocksVersion(string host)
        {
            int space = host.IndexOf(' ');
            if (space <= 0)
            {
                return host;
            }
            string version = host.Substring(0, space);
            // SOCKS 版本号：5 或 4
            if (version == "5" || version == "4")
            {
                return host.Substring(space + 1).Trim();
            }
            return host;
        }

        /// <summary>
        /// 去掉 IPv6 地址可能带的方括号
        /// </summary>
        private static string TrimBrackets(string host)
        {
            return host.Trim('[', ']');
        }

        /// <summary>
        /// 判断列表中是否已包含相同路线
        /// </summary>
        private static bool ContainsRoute(List<ProxyRoute> routes, ProxyRoute route)
        {
            foreach (ProxyRoute existing in routes)
            {
                if (string.Equals(existing.Key, route.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
