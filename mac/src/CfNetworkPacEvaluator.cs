using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudePacProxy
{
    /// <summary>
    /// 用 macOS 自带的 CFNetwork 执行 PAC 脚本，把结果转成候选路线。
    /// 同一时间只执行一个脚本（CFNetwork 的脚本引擎不保证并发安全），单次执行有超时，防止脚本死循环卡住请求。
    /// SOCKS 代理与本程序不支持的类型会被跳过（与 Windows 版一致）。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public class CfNetworkPacEvaluator
    {
        /// <summary>
        /// 保证同一时间只执行一个脚本的锁
        /// </summary>
        private readonly object evaluateLock = new object();

        /// <summary>
        /// 代理字典的键：类型
        /// </summary>
        private readonly IntPtr typeKey;

        /// <summary>
        /// 代理字典的键：主机名
        /// </summary>
        private readonly IntPtr hostKey;

        /// <summary>
        /// 代理字典的键：端口
        /// </summary>
        private readonly IntPtr portKey;

        /// <summary>
        /// 代理类型取值：直连
        /// </summary>
        private readonly string typeNone;

        /// <summary>
        /// 代理类型取值：HTTP 代理
        /// </summary>
        private readonly string typeHttp;

        /// <summary>
        /// 代理类型取值：用于 HTTPS 地址的 HTTP 代理（同样是普通的 CONNECT 代理）
        /// </summary>
        private readonly string typeHttps;

        /// <summary>
        /// 加载 CFNetwork 并读取代理字典用到的常量；不在 macOS 上运行时抛出异常
        /// </summary>
        public CfNetworkPacEvaluator()
        {
            IntPtr library = NativeLibrary.Load(CoreFoundationInterop.CFNetworkLibrary);
            typeKey = CoreFoundationInterop.ReadConstant(library, "kCFProxyTypeKey");
            hostKey = CoreFoundationInterop.ReadConstant(library, "kCFProxyHostNameKey");
            portKey = CoreFoundationInterop.ReadConstant(library, "kCFProxyPortNumberKey");
            typeNone = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.ReadConstant(library, "kCFProxyTypeNone"));
            typeHttp = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.ReadConstant(library, "kCFProxyTypeHTTP"));
            typeHttps = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.ReadConstant(library, "kCFProxyTypeHTTPS"));
        }

        /// <summary>
        /// 执行 PAC：成功时返回候选路线（至少一条），失败时返回 null 并给出原因
        /// </summary>
        public List<ProxyRoute> Evaluate(string script, string url, out string error)
        {
            // 执行一次 PAC 的最长时间
            int timeoutMs = MacConstants.PacEvaluateTimeoutMs;
            if (!Monitor.TryEnter(evaluateLock, timeoutMs))
            {
                error = "等待执行 PAC 超时（上一个脚本仍在执行）";
                return null;
            }
            try
            {
                string innerError = null;
                Task<List<ProxyRoute>> task = Task.Run(() => EvaluateCore(script, url, out innerError));
                if (!task.Wait(timeoutMs))
                {
                    error = "执行 PAC 超时（超过 " + timeoutMs + " 毫秒）";
                    return null;
                }
                error = innerError;
                return task.Result;
            }
            catch (Exception ex)
            {
                AppLogger.Error("执行 PAC 时发生异常：" + url, ex);
                error = "执行 PAC 时发生异常：" + ex.GetBaseException().Message;
                return null;
            }
            finally
            {
                Monitor.Exit(evaluateLock);
            }
        }

        /// <summary>
        /// 调用 CFNetworkCopyProxiesForAutoConfigurationScript 并解析结果
        /// </summary>
        private List<ProxyRoute> EvaluateCore(string script, string url, out string error)
        {
            IntPtr cfScript = IntPtr.Zero;
            IntPtr cfUrlString = IntPtr.Zero;
            IntPtr cfUrl = IntPtr.Zero;
            IntPtr cfError = IntPtr.Zero;
            IntPtr proxies = IntPtr.Zero;
            try
            {
                cfScript = CoreFoundationInterop.CreateString(script);
                cfUrlString = CoreFoundationInterop.CreateString(url);
                cfUrl = CoreFoundationInterop.CFURLCreateWithString(IntPtr.Zero, cfUrlString, IntPtr.Zero);
                if (cfUrl == IntPtr.Zero)
                {
                    error = "无法识别的地址：" + url;
                    return null;
                }
                proxies = CoreFoundationInterop.CFNetworkCopyProxiesForAutoConfigurationScript(cfScript, cfUrl, out cfError);
                if (proxies == IntPtr.Zero)
                {
                    error = "执行 PAC 失败：" + DescribeError(cfError);
                    return null;
                }
                error = null;
                return ParseProxies(proxies);
            }
            finally
            {
                ReleaseIfNotNull(proxies);
                ReleaseIfNotNull(cfError);
                ReleaseIfNotNull(cfUrl);
                ReleaseIfNotNull(cfUrlString);
                ReleaseIfNotNull(cfScript);
            }
        }

        /// <summary>
        /// 把 CFNetwork 返回的代理字典数组转成候选路线；没有任何可用条目时视为直连
        /// </summary>
        private List<ProxyRoute> ParseProxies(IntPtr proxies)
        {
            List<ProxyRoute> routes = new List<ProxyRoute>();
            nint count = CoreFoundationInterop.CFArrayGetCount(proxies);
            for (nint i = 0; i < count; i++)
            {
                IntPtr entry = CoreFoundationInterop.CFArrayGetValueAtIndex(proxies, i);
                string type = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.CFDictionaryGetValue(entry, typeKey));
                if (type == typeNone)
                {
                    routes.Add(ProxyRoute.Direct());
                    continue;
                }
                if (type != typeHttp && type != typeHttps)
                {
                    // SOCKS 等类型本程序不支持，跳过（与 Windows 版一致）
                    continue;
                }
                string host = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.CFDictionaryGetValue(entry, hostKey));
                if (string.IsNullOrWhiteSpace(host))
                {
                    continue;
                }
                // PAC 未写端口时按 HTTP 默认端口
                int port = CoreFoundationInterop.ToInt32(CoreFoundationInterop.CFDictionaryGetValue(entry, portKey)) ?? AppConstants.DefaultHttpPort;
                routes.Add(ProxyRoute.Proxy(host, port));
            }
            if (routes.Count == 0)
            {
                routes.Add(ProxyRoute.Direct());
            }
            return routes;
        }

        /// <summary>
        /// 取得 CFError 的描述；没有错误对象时返回“未知原因”
        /// </summary>
        private static string DescribeError(IntPtr cfError)
        {
            if (cfError == IntPtr.Zero)
            {
                return "未知原因";
            }
            IntPtr description = CoreFoundationInterop.CFErrorCopyDescription(cfError);
            try
            {
                return CoreFoundationInterop.ToManagedString(description) ?? "未知原因";
            }
            finally
            {
                ReleaseIfNotNull(description);
            }
        }

        /// <summary>
        /// 释放非空的 CoreFoundation 对象
        /// </summary>
        private static void ReleaseIfNotNull(IntPtr cf)
        {
            if (cf != IntPtr.Zero)
            {
                CoreFoundationInterop.CFRelease(cf);
            }
        }
    }
}
