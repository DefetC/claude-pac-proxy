using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudePacProxy
{
    /// <summary>
    /// 用 macOS 自带的 CFNetwork 执行 PAC 脚本，把结果转成候选路线（直连、HTTP 代理、SOCKS 代理）。
    /// CFNetwork 只认得“SOCKS host:port”，执行前用 PacScriptWrapper 把 SOCKS4、SOCKS5 写法改写成 SOCKS。
    /// 同一时间只执行一个脚本（CFNetwork 的脚本引擎不保证并发安全），单次执行有超时，防止脚本死循环卡住请求。
    /// 本程序不支持的类型会被跳过并记下来；一条可用路线都没有时返回空列表，由调用方按“PAC 走不通”处理。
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
        /// 代理类型取值：SOCKS 代理（PAC 中的 SOCKS、SOCKS5 等条目）
        /// </summary>
        private readonly string typeSocks;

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
            typeSocks = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.ReadConstant(library, "kCFProxyTypeSOCKS"));
        }

        /// <summary>
        /// 执行 PAC：成功时返回候选路线（可能为空列表，表示没有本程序能用的条目），失败时返回 null 并给出原因
        /// </summary>
        /// <param name="script">PAC 脚本内容</param>
        /// <param name="url">要判定的请求地址</param>
        /// <param name="skipped">被跳过的不支持条目的描述；没有时为 null</param>
        /// <param name="error">失败原因</param>
        public List<ProxyRoute> Evaluate(string script, string url, out string skipped, out string error)
        {
            skipped = null;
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
                string innerSkipped = null;
                Task<List<ProxyRoute>> task = Task.Run(() => EvaluateCore(script, url, out innerSkipped, out innerError));
                if (!task.Wait(timeoutMs))
                {
                    error = "执行 PAC 超时（超过 " + timeoutMs + " 毫秒）";
                    return null;
                }
                error = innerError;
                skipped = innerSkipped;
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
        private List<ProxyRoute> EvaluateCore(string script, string url, out string skipped, out string error)
        {
            skipped = null;
            IntPtr cfScript = IntPtr.Zero;
            IntPtr cfUrlString = IntPtr.Zero;
            IntPtr cfUrl = IntPtr.Zero;
            IntPtr cfError = IntPtr.Zero;
            IntPtr proxies = IntPtr.Zero;
            try
            {
                // CFNetwork 只认得 SOCKS 写法，先把 SOCKS4、SOCKS5 写法改写成 SOCKS
                cfScript = CoreFoundationInterop.CreateString(PacScriptWrapper.Wrap(script));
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
                return ParseProxies(proxies, out skipped);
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
        /// 把 CFNetwork 返回的代理字典数组转成候选路线；本程序不支持的条目跳过并记入 skipped。
        /// 一条可用路线都没有时返回空列表（不再当作直连），由调用方按“PAC 走不通”处理
        /// </summary>
        private List<ProxyRoute> ParseProxies(IntPtr proxies, out string skipped)
        {
            List<ProxyRoute> routes = new List<ProxyRoute>();
            List<string> skippedItems = new List<string>();
            nint count = CoreFoundationInterop.CFArrayGetCount(proxies);
            for (nint i = 0; i < count; i++)
            {
                IntPtr entry = CoreFoundationInterop.CFArrayGetValueAtIndex(proxies, i);
                string type = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.CFDictionaryGetValue(entry, typeKey));
                if (type == typeNone)
                {
                    AddIfAbsent(routes, ProxyRoute.Direct());
                    continue;
                }
                string host = CoreFoundationInterop.ToManagedString(CoreFoundationInterop.CFDictionaryGetValue(entry, hostKey));
                int? port = CoreFoundationInterop.ToInt32(CoreFoundationInterop.CFDictionaryGetValue(entry, portKey));
                bool isSocks = type == typeSocks;
                if ((type != typeHttp && type != typeHttps && !isSocks) || string.IsNullOrWhiteSpace(host))
                {
                    // 本程序不支持的类型，或缺少主机名的条目
                    skippedItems.Add(type + " " + (host ?? "（无主机名）") + (port.HasValue ? ":" + port.Value : string.Empty));
                    continue;
                }
                if (isSocks)
                {
                    // PAC 未写端口时按 SOCKS 默认端口
                    AddIfAbsent(routes, ProxyRoute.Socks(host, port ?? AppConstants.DefaultSocksPort));
                }
                else
                {
                    // PAC 未写端口时按 HTTP 默认端口
                    AddIfAbsent(routes, ProxyRoute.Proxy(host, port ?? AppConstants.DefaultHttpPort));
                }
            }
            skipped = skippedItems.Count > 0 ? "跳过不支持的条目：" + string.Join("；", skippedItems) : null;
            return routes;
        }

        /// <summary>
        /// 路线不在列表中时才加入（例如“SOCKS5 a:1080; SOCKS a:1080”包装改写后是两条相同的路线，只保留一条）
        /// </summary>
        private static void AddIfAbsent(List<ProxyRoute> routes, ProxyRoute route)
        {
            foreach (ProxyRoute existing in routes)
            {
                if (string.Equals(existing.Key, route.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            routes.Add(route);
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
