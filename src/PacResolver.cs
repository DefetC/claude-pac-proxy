using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 为每个请求决定路线，支持两种 PAC 来源：
    /// 固定地址——始终执行地址记录中最近一次使用的脚本地址，不受 Windows 开关影响；
    /// 跟随 Windows——判定顺序与浏览器一致：自动检测（WPAD）→ 设置脚本（PAC）→ 手动代理 → 直连。
    /// 脚本地址下载不到时，可改用本地缓存的上一份 PAC（可关闭）。
    /// PAC 脚本交给 Windows 自带的 WinHTTP 执行，不自己解析。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class PacResolver : IDisposable, IRouteResolver
    {
        /// <summary>
        /// WinHTTP 错误码：无法下载 PAC 脚本
        /// </summary>
        private const int ErrorUnableToDownloadScript = 12167;

        /// <summary>
        /// WinHTTP 错误码：PAC 脚本执行出错
        /// </summary>
        private const int ErrorBadAutoProxyScript = 12166;

        /// <summary>
        /// WinHTTP 错误码：自动检测失败
        /// </summary>
        private const int ErrorAutoDetectionFailed = 12180;

        /// <summary>
        /// WinHTTP 错误码：超时
        /// </summary>
        private const int ErrorTimeout = 12002;

        /// <summary>
        /// WinHTTP 错误码：域名无法解析
        /// </summary>
        private const int ErrorNameNotResolved = 12007;

        /// <summary>
        /// WinHTTP 错误码：无法连接服务器
        /// </summary>
        private const int ErrorCannotConnect = 12029;

        /// <summary>
        /// 保护 WinHTTP 会话句柄的锁
        /// </summary>
        private readonly object sessionLock = new object();

        /// <summary>
        /// 保护设置快照、判定缓存、PAC 状态的锁
        /// </summary>
        private readonly object cacheLock = new object();

        /// <summary>
        /// 保护自动检测（WPAD）状态的锁（加锁顺序：cacheLock 可以在外层，wpadLock 内不得再获取 cacheLock）
        /// </summary>
        private readonly object wpadLock = new object();

        /// <summary>
        /// 判定结果缓存：键为“协议://主机”，值为（过期时间，结果）
        /// </summary>
        private readonly Dictionary<string, Tuple<DateTime, ResolveResult>> routeCache =
            new Dictionary<string, Tuple<DateTime, ResolveResult>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 暂时不可用的 PAC 地址：键为 PAC 地址，值为可以再次尝试的时间
        /// </summary>
        private readonly Dictionary<string, DateTime> pacUnavailableUntil =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 执行 PAC 用的 WinHTTP 会话句柄
        /// </summary>
        private IntPtr session = IntPtr.Zero;

        /// <summary>
        /// 是否需要重建 WinHTTP 会话（设置变化后丢弃 WinHTTP 缓存的旧脚本）
        /// </summary>
        private volatile bool sessionResetRequested;

        /// <summary>
        /// 最近一次读取到的 Windows 代理设置
        /// </summary>
        private SystemProxyConfig cachedConfig;

        /// <summary>
        /// 最近一次读取 Windows 代理设置的时间
        /// </summary>
        private DateTime cachedConfigAt = DateTime.MinValue;

        /// <summary>
        /// Windows 代理设置的特征值，用于判断设置是否变化
        /// </summary>
        private string configSignature;

        /// <summary>
        /// 自动检测（WPAD）发现并验证可用的 PAC 地址
        /// </summary>
        private string wpadPacUrl;

        /// <summary>
        /// 自动检测（WPAD）结果的过期时间
        /// </summary>
        private DateTime wpadExpireAt = DateTime.MinValue;

        /// <summary>
        /// 是否正在后台进行自动检测
        /// </summary>
        private bool wpadDetecting;

        /// <summary>
        /// 自动检测（WPAD）状态描述
        /// </summary>
        private string wpadStatus = "未检测";

        /// <summary>
        /// 最近一次 PAC 失败的描述
        /// </summary>
        private string lastPacError;

        /// <summary>
        /// 最近一次 PAC 失败的时间
        /// </summary>
        private DateTime lastPacErrorAt = DateTime.MinValue;

        /// <summary>
        /// PAC 本地缓存
        /// </summary>
        private readonly PacCacheStore pacCache = new PacCacheStore();

        /// <summary>
        /// PAC 来源是否为固定地址（由托盘程序按配置设置）
        /// </summary>
        private volatile bool useFixedPac;

        /// <summary>
        /// 固定地址模式下使用的脚本地址
        /// </summary>
        private volatile string fixedPacUrl;

        /// <summary>
        /// 脚本地址下载不到时是否改用本地缓存
        /// </summary>
        private volatile bool pacCacheEnabled = true;

        /// <summary>
        /// 最近一次因在线 PAC 不可用而改用本地缓存的时间
        /// </summary>
        private DateTime lastCacheUsedAt = DateTime.MinValue;

        /// <summary>
        /// 最近一次改用本地缓存时的脚本地址（用于控制日志频率）
        /// </summary>
        private string lastCacheUsedUrl;

        /// <summary>
        /// 最近一段时间内是否因在线 PAC 不可用而用过本地缓存
        /// </summary>
        public bool PacCacheRecentlyUsed
        {
            get
            {
                lock (cacheLock)
                {
                    // 判断 PAC“最近失败”的时间窗口
                    return lastCacheUsedAt > DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                }
            }
        }

        /// <summary>
        /// 设置 PAC 来源与缓存开关；有变化时清空判定缓存，立即按新规则判定
        /// </summary>
        /// <param name="fixedSource">是否使用固定地址</param>
        /// <param name="fixedUrl">固定地址模式下使用的脚本地址</param>
        /// <param name="cacheEnabled">脚本地址下载不到时是否改用本地缓存</param>
        public void UpdatePacOptions(bool fixedSource, string fixedUrl, bool cacheEnabled)
        {
            string normalizedUrl = string.IsNullOrWhiteSpace(fixedUrl) ? null : fixedUrl.Trim();
            lock (cacheLock)
            {
                bool changed = useFixedPac != fixedSource
                    || !string.Equals(fixedPacUrl, normalizedUrl, StringComparison.Ordinal)
                    || pacCacheEnabled != cacheEnabled;
                useFixedPac = fixedSource;
                fixedPacUrl = normalizedUrl;
                pacCacheEnabled = cacheEnabled;
                if (!changed)
                {
                    return;
                }
                routeCache.Clear();
                pacUnavailableUntil.Clear();
                lastPacErrorAt = DateTime.MinValue;
                lastCacheUsedAt = DateTime.MinValue;
            }
            AppLogger.Info("Claude 分流规则：" + (fixedSource ? "固定 PAC 地址 " + (normalizedUrl ?? "（未设置）") : "跟随 Windows 代理设置")
                + "，本地缓存" + (cacheEnabled ? "开启" : "关闭"));
        }

        /// <summary>
        /// 获取脚本地址的本地缓存时间；没有缓存时返回 null
        /// </summary>
        public DateTime? GetPacCacheTime(string pacUrl)
        {
            if (string.IsNullOrWhiteSpace(pacUrl))
            {
                return null;
            }
            return pacCache.GetCacheTime(pacUrl);
        }

        /// <summary>
        /// 最近一次 PAC 失败的描述
        /// </summary>
        public string LastPacError
        {
            get
            {
                lock (cacheLock)
                {
                    return lastPacError;
                }
            }
        }

        /// <summary>
        /// 最近一段时间内 PAC 是否失败过
        /// </summary>
        public bool PacRecentlyFailed
        {
            get
            {
                lock (cacheLock)
                {
                    // 判断 PAC“最近失败”的时间窗口
                    return lastPacErrorAt > DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                }
            }
        }

        /// <summary>
        /// 自动检测（WPAD）状态描述
        /// </summary>
        public string WpadStatus
        {
            get
            {
                lock (wpadLock)
                {
                    return wpadStatus;
                }
            }
        }

        /// <summary>
        /// 获取当前的 Windows 代理设置（带 1 秒缓存）
        /// </summary>
        public SystemProxyConfig GetCurrentConfig()
        {
            lock (cacheLock)
            {
                RefreshConfigIfNeeded();
                return cachedConfig;
            }
        }

        /// <summary>
        /// 丢弃所有缓存，下次判定时重新读取设置并重新执行 PAC
        /// </summary>
        public void Invalidate()
        {
            lock (cacheLock)
            {
                cachedConfigAt = DateTime.MinValue;
                routeCache.Clear();
                pacUnavailableUntil.Clear();
                lastPacErrorAt = DateTime.MinValue;
            }
            sessionResetRequested = true;
        }

        /// <summary>
        /// 为指定地址判定路线
        /// </summary>
        public ResolveResult Resolve(string url, string host)
        {
            // 本机地址始终直连
            if (HostPortParser.IsLoopback(host))
            {
                return ResolveResult.DirectBecause("本机地址");
            }
            string cacheKey = BuildCacheKey(url, host);
            SystemProxyConfig config;
            lock (cacheLock)
            {
                RefreshConfigIfNeeded();
                config = cachedConfig;
                Tuple<DateTime, ResolveResult> cached;
                if (routeCache.TryGetValue(cacheKey, out cached) && cached.Item1 > DateTime.Now)
                {
                    return cached.Item2;
                }
            }
            int cacheSeconds;
            ResolveResult result = Compute(url, host, config, out cacheSeconds);
            lock (cacheLock)
            {
                // 缓存条目过多时整体清空，防止无限增长
                if (routeCache.Count >= AppConstants.RouteCacheMaxEntries)
                {
                    routeCache.Clear();
                }
                routeCache[cacheKey] = Tuple.Create(DateTime.Now.AddSeconds(cacheSeconds), result);
            }
            return result;
        }

        /// <summary>
        /// 释放 WinHTTP 会话，停止 PAC 本地缓存服务
        /// </summary>
        public void Dispose()
        {
            lock (sessionLock)
            {
                if (session != IntPtr.Zero)
                {
                    NativeMethods.WinHttpCloseHandle(session);
                    session = IntPtr.Zero;
                }
            }
            pacCache.Dispose();
        }

        /// <summary>
        /// 按 PAC 来源计算路线：固定地址只执行该地址的 PAC；跟随 Windows 时按 Windows 设置的顺序
        /// </summary>
        private ResolveResult Compute(string url, string host, SystemProxyConfig config, out int cacheSeconds)
        {
            // PAC 判定结果的缓存时间
            cacheSeconds = AppConstants.RouteCacheSeconds;
            List<ProxyRoute> routes;
            string error;
            string source;

            if (useFixedPac)
            {
                return ComputeWithFixedPac(url, ref cacheSeconds);
            }

            // 第一步：自动检测（WPAD）。结果在后台获得，尚未获得时直接进入下一步
            if (config.AutoDetect)
            {
                string wpadUrl = GetWpadPacUrl();
                if (wpadUrl != null && TryEvaluateWithCache(wpadUrl, url, out routes, out error))
                {
                    return new ResolveResult(routes, "自动检测PAC");
                }
            }

            // 第二步：设置脚本（PAC），下载不到时可改用本地缓存
            if (config.UseScript && !string.IsNullOrWhiteSpace(config.ScriptUrl))
            {
                if (TryEvaluateScript(config.ScriptUrl, url, "PAC脚本", out routes, out source, out error))
                {
                    return new ResolveResult(routes, source);
                }
                RecordPacError(error);
                // PAC 不可用时判定结果只短暂缓存
                cacheSeconds = AppConstants.RouteFailureCacheSeconds;
            }

            // 第三步：手动代理服务器
            if (config.UseManualProxy && !string.IsNullOrWhiteSpace(config.ManualProxyServer))
            {
                if (IsBypassed(host, config.ManualBypass))
                {
                    return ResolveResult.DirectBecause("手动代理例外");
                }
                ProxyRoute manual = ParseManualProxy(config.ManualProxyServer, url);
                if (manual != null)
                {
                    List<ProxyRoute> manualRoutes = new List<ProxyRoute>();
                    manualRoutes.Add(manual);
                    return new ResolveResult(manualRoutes, "手动代理");
                }
            }

            // 第四步：直连（属于“PAC 走不通”，开启阻止时由本地代理拒绝）
            if (config.UseScript)
            {
                return ResolveResult.PacUnavailableBecause("PAC不可用");
            }
            return ResolveResult.PacUnavailableBecause("未配置代理");
        }

        /// <summary>
        /// 固定地址模式：只执行固定的脚本地址，不看 Windows 的“使用设置脚本”“自动检测”“手动代理”开关
        /// </summary>
        private ResolveResult ComputeWithFixedPac(string url, ref int cacheSeconds)
        {
            string pacUrl = fixedPacUrl;
            if (pacUrl == null)
            {
                return ResolveResult.PacUnavailableBecause("未设置PAC地址");
            }
            List<ProxyRoute> routes;
            string source;
            string error;
            if (TryEvaluateScript(pacUrl, url, "固定PAC", out routes, out source, out error))
            {
                return new ResolveResult(routes, source);
            }
            RecordPacError(error);
            // PAC 不可用时判定结果只短暂缓存
            cacheSeconds = AppConstants.RouteFailureCacheSeconds;
            return ResolveResult.PacUnavailableBecause("PAC不可用");
        }

        /// <summary>
        /// 执行脚本地址上的 PAC；在线执行成功时顺便按需更新本地缓存，
        /// 下载不到时（开启缓存的前提下）改用本地缓存的上一份 PAC
        /// </summary>
        /// <param name="pacUrl">脚本地址</param>
        /// <param name="url">要判定的请求地址</param>
        /// <param name="onlineSource">在线执行成功时的判定来源名称</param>
        /// <param name="routes">候选路线</param>
        /// <param name="source">实际的判定来源（在线或缓存）</param>
        /// <param name="error">失败描述</param>
        private bool TryEvaluateScript(string pacUrl, string url, string onlineSource, out List<ProxyRoute> routes, out string source, out string error)
        {
            source = onlineSource;
            bool cacheEnabled = pacCacheEnabled;
            if (TryEvaluateWithCache(pacUrl, url, out routes, out error))
            {
                if (cacheEnabled)
                {
                    pacCache.RefreshIfDue(pacUrl);
                }
                return true;
            }
            if (!cacheEnabled)
            {
                return false;
            }
            string localUrl = pacCache.GetLocalUrl(pacUrl);
            if (localUrl == null)
            {
                error += "（本地没有可用的缓存）";
                return false;
            }
            string cacheError;
            if (TryEvaluateWithCache(localUrl, url, out routes, out cacheError))
            {
                source = "PAC缓存";
                RecordCacheFallback(pacUrl, error);
                return true;
            }
            error += "；本地缓存也无法执行：" + cacheError;
            return false;
        }

        /// <summary>
        /// 记录改用本地缓存（同一个地址持续使用缓存期间只记录一次日志，中断超过一分钟后再次使用时重新记录）
        /// </summary>
        private void RecordCacheFallback(string pacUrl, string reason)
        {
            bool shouldLog;
            lock (cacheLock)
            {
                // 判断 PAC“最近失败”的时间窗口
                shouldLog = !string.Equals(pacUrl, lastCacheUsedUrl, StringComparison.OrdinalIgnoreCase)
                    || lastCacheUsedAt < DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                lastCacheUsedUrl = pacUrl;
                lastCacheUsedAt = DateTime.Now;
            }
            if (shouldLog)
            {
                DateTime? cachedAt = pacCache.GetCacheTime(pacUrl);
                string cachedAtText = cachedAt.HasValue ? cachedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "未知";
                AppLogger.Warn(reason + "；已改用本地缓存（保存于 " + cachedAtText + "）");
            }
        }

        /// <summary>
        /// 读取 Windows 代理设置（调用方须持有 cacheLock）；设置变化时清空缓存
        /// </summary>
        private void RefreshConfigIfNeeded()
        {
            DateTime now = DateTime.Now;
            // 系统代理设置的读取缓存时间
            if (cachedConfig != null && (now - cachedConfigAt).TotalMilliseconds < AppConstants.SystemSettingsCacheMs)
            {
                return;
            }
            SystemProxyConfig latest;
            try
            {
                latest = SystemProxySettings.Read();
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取 Windows 代理设置失败，沿用上一次的设置", ex);
                if (cachedConfig == null)
                {
                    cachedConfig = new SystemProxyConfig();
                }
                cachedConfigAt = now;
                return;
            }
            string signature = latest.Signature();
            if (!string.Equals(signature, configSignature, StringComparison.Ordinal))
            {
                bool autoDetectChanged = cachedConfig == null || cachedConfig.AutoDetect != latest.AutoDetect;
                AppLogger.Info("Windows 代理设置：" + latest.Describe());
                configSignature = signature;
                routeCache.Clear();
                pacUnavailableUntil.Clear();
                lastPacErrorAt = DateTime.MinValue;
                sessionResetRequested = true;
                if (autoDetectChanged)
                {
                    ResetWpad();
                }
            }
            cachedConfig = latest;
            cachedConfigAt = now;
        }

        /// <summary>
        /// 执行 PAC；同一个 PAC 地址下载失败后，在一段时间内直接返回失败，避免每个请求都等待超时
        /// </summary>
        private bool TryEvaluateWithCache(string pacUrl, string url, out List<ProxyRoute> routes, out string error)
        {
            routes = null;
            lock (cacheLock)
            {
                DateTime until;
                if (pacUnavailableUntil.TryGetValue(pacUrl, out until) && until > DateTime.Now)
                {
                    error = "PAC 暂不可用（最近一次下载失败，稍后自动重试）：" + pacUrl;
                    return false;
                }
            }
            int errorCode;
            bool success;
            lock (sessionLock)
            {
                EnsureSession();
                success = EvaluatePac(session, pacUrl, url, out routes, out errorCode, out error);
            }
            if (!success && IsScriptUnavailableError(errorCode))
            {
                lock (cacheLock)
                {
                    // PAC 下载失败后再次尝试前的等待时间
                    pacUnavailableUntil[pacUrl] = DateTime.Now.AddSeconds(AppConstants.PacRetrySeconds);
                }
            }
            return success;
        }

        /// <summary>
        /// 确保 WinHTTP 会话可用（调用方须持有 sessionLock）
        /// </summary>
        private void EnsureSession()
        {
            if (sessionResetRequested && session != IntPtr.Zero)
            {
                NativeMethods.WinHttpCloseHandle(session);
                session = IntPtr.Zero;
            }
            sessionResetRequested = false;
            if (session == IntPtr.Zero)
            {
                session = OpenSession();
            }
        }

        /// <summary>
        /// 打开 WinHTTP 会话：以“不使用代理”的方式打开，保证下载 PAC 时直连
        /// </summary>
        private static IntPtr OpenSession()
        {
            // 不使用代理的访问类型
            IntPtr handle = NativeMethods.WinHttpOpen(AppConstants.UserAgent, NativeMethods.WINHTTP_ACCESS_TYPE_NO_PROXY, null, null, 0);
            if (handle == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "打开 WinHTTP 会话失败");
            }
            // PAC 下载的超时时间
            int timeout = AppConstants.PacDownloadTimeoutMs;
            NativeMethods.WinHttpSetTimeouts(handle, timeout, timeout, timeout, timeout);
            return handle;
        }

        /// <summary>
        /// 调用 WinHTTP 执行 PAC，得到候选路线
        /// </summary>
        private static bool EvaluatePac(IntPtr winHttpSession, string pacUrl, string url, out List<ProxyRoute> routes, out int errorCode, out string error)
        {
            routes = null;
            errorCode = 0;
            error = null;
            WinHttpAutoProxyOptions options = new WinHttpAutoProxyOptions();
            // 使用指定的 PAC 脚本地址
            options.dwFlags = NativeMethods.WINHTTP_AUTOPROXY_CONFIG_URL;
            options.lpszAutoConfigUrl = pacUrl;
            options.fAutoLogonIfChallenged = true;
            WinHttpProxyInfo info;
            if (!NativeMethods.WinHttpGetProxyForUrl(winHttpSession, url, ref options, out info))
            {
                errorCode = Marshal.GetLastWin32Error();
                error = "执行 PAC 失败（" + pacUrl + "）：" + DescribeWinHttpError(errorCode);
                return false;
            }
            string proxyList = TakeGlobalString(info.lpszProxy);
            TakeGlobalString(info.lpszProxyBypass);
            routes = ParsePacProxyList(info.dwAccessType, proxyList);
            return true;
        }

        /// <summary>
        /// 解析 WinHTTP 返回的代理列表
        /// </summary>
        private static List<ProxyRoute> ParsePacProxyList(int accessType, string proxyList)
        {
            List<ProxyRoute> routes = new List<ProxyRoute>();
            // WinHTTP 访问类型为“不使用代理”时表示 PAC 判定直连
            if (accessType == NativeMethods.WINHTTP_ACCESS_TYPE_NO_PROXY || string.IsNullOrWhiteSpace(proxyList))
            {
                routes.Add(ProxyRoute.Direct());
                return routes;
            }
            foreach (string item in proxyList.Split(new char[] { ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                // 跳过可能出现的 PROXY/HTTP/HTTPS 关键字
                if (IsProxyKeyword(item))
                {
                    continue;
                }
                // 代理未写端口时默认 80
                ProxyRoute route = ProxyRoute.TryParse(item, AppConstants.DefaultHttpPort);
                if (route != null && !ContainsRoute(routes, route))
                {
                    routes.Add(route);
                }
            }
            if (routes.Count == 0)
            {
                routes.Add(ProxyRoute.Direct());
            }
            return routes;
        }

        /// <summary>
        /// 判断是否为 PAC 结果中的关键字
        /// </summary>
        private static bool IsProxyKeyword(string item)
        {
            return string.Equals(item, "PROXY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item, "HTTP", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item, "HTTPS", StringComparison.OrdinalIgnoreCase);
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

        /// <summary>
        /// 获取自动检测到的 PAC 地址；结果过期时在后台重新检测，不阻塞当前请求
        /// </summary>
        private string GetWpadPacUrl()
        {
            lock (wpadLock)
            {
                if (DateTime.Now >= wpadExpireAt && !wpadDetecting)
                {
                    wpadDetecting = true;
                    wpadStatus = "检测中";
                    ThreadPool.QueueUserWorkItem(DetectWpadWorker);
                }
                return wpadPacUrl;
            }
        }

        /// <summary>
        /// 清空自动检测结果（调用方可能持有 cacheLock）
        /// </summary>
        private void ResetWpad()
        {
            lock (wpadLock)
            {
                wpadPacUrl = null;
                wpadExpireAt = DateTime.MinValue;
                wpadStatus = "未检测";
            }
        }

        /// <summary>
        /// 后台线程：执行自动检测并保存结果
        /// </summary>
        private void DetectWpadWorker(object state)
        {
            string found = null;
            try
            {
                found = DetectAndVerifyWpad();
            }
            catch (Exception ex)
            {
                AppLogger.Error("自动检测（WPAD）时发生异常", ex);
            }
            bool changed;
            lock (wpadLock)
            {
                changed = !string.Equals(found, wpadPacUrl, StringComparison.OrdinalIgnoreCase);
                wpadPacUrl = found;
                // 成功与失败分别缓存不同时长
                wpadExpireAt = found != null
                    ? DateTime.Now.AddMinutes(AppConstants.WpadSuccessCacheMinutes)
                    : DateTime.Now.AddMinutes(AppConstants.WpadFailureCacheMinutes);
                wpadDetecting = false;
                wpadStatus = found != null ? "已发现 " + found : "未发现可用的 PAC";
            }
            if (changed)
            {
                lock (cacheLock)
                {
                    routeCache.Clear();
                }
            }
        }

        /// <summary>
        /// 发现 PAC 地址，并实际执行一次确认可用；不可用时返回空
        /// </summary>
        private static string DetectAndVerifyWpad()
        {
            IntPtr urlPointer;
            // 通过 DHCP 与 DNS 两种方式发现 PAC 地址
            if (!NativeMethods.WinHttpDetectAutoProxyConfigUrl(NativeMethods.WINHTTP_AUTO_DETECT_TYPE_DHCP | NativeMethods.WINHTTP_AUTO_DETECT_TYPE_DNS_A, out urlPointer))
            {
                AppLogger.Info("自动检测（WPAD）：未发现 PAC 地址（" + DescribeWinHttpError(Marshal.GetLastWin32Error()) + "）");
                return null;
            }
            string url = TakeGlobalString(urlPointer);
            // 使用独立的会话验证，避免长时间占用主会话
            IntPtr probeSession = OpenSession();
            try
            {
                List<ProxyRoute> routes;
                int errorCode;
                string error;
                // 用测试地址实际执行一次，确认 PAC 能下载并执行
                if (EvaluatePac(probeSession, url, AppConstants.WpadVerifyUrl, out routes, out errorCode, out error))
                {
                    AppLogger.Info("自动检测（WPAD）：发现可用的 PAC " + url);
                    return url;
                }
                AppLogger.Warn("自动检测（WPAD）：发现 " + url + "，但无法使用。" + error);
                return null;
            }
            finally
            {
                NativeMethods.WinHttpCloseHandle(probeSession);
            }
        }

        /// <summary>
        /// 记录 PAC 失败
        /// </summary>
        private void RecordPacError(string error)
        {
            bool shouldLog;
            lock (cacheLock)
            {
                // 同样的错误一分钟内只记录一次日志
                shouldLog = !string.Equals(error, lastPacError, StringComparison.Ordinal)
                    || lastPacErrorAt < DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                lastPacError = error;
                lastPacErrorAt = DateTime.Now;
            }
            if (shouldLog)
            {
                AppLogger.Warn(error);
            }
        }

        /// <summary>
        /// 判断手动代理的例外列表是否包含该主机（支持 * 通配符与 &lt;local&gt;）
        /// </summary>
        private static bool IsBypassed(string host, string bypassList)
        {
            if (string.IsNullOrWhiteSpace(bypassList))
            {
                return false;
            }
            foreach (string raw in bypassList.Split(new char[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string entry = raw.Trim();
                // <local> 表示不含点号的本地主机名
                if (string.Equals(entry, "<local>", StringComparison.OrdinalIgnoreCase))
                {
                    if (host.IndexOf('.') < 0)
                    {
                        return true;
                    }
                    continue;
                }
                string pattern = "^" + Regex.Escape(entry).Replace("\\*", ".*") + "$";
                if (Regex.IsMatch(host, pattern, RegexOptions.IgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 解析手动代理服务器设置，支持按协议分别配置
        /// </summary>
        private static ProxyRoute ParseManualProxy(string server, string url)
        {
            // 手动代理未写端口时默认 80
            int defaultPort = AppConstants.DefaultHttpPort;
            if (server.IndexOf('=') < 0)
            {
                return ProxyRoute.TryParse(server, defaultPort);
            }
            string scheme = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
            string fallback = null;
            foreach (string part in server.Split(';'))
            {
                int equals = part.IndexOf('=');
                if (equals <= 0)
                {
                    continue;
                }
                string key = part.Substring(0, equals).Trim();
                string value = part.Substring(equals + 1).Trim();
                if (string.Equals(key, scheme, StringComparison.OrdinalIgnoreCase))
                {
                    return ProxyRoute.TryParse(value, defaultPort);
                }
                if (string.Equals(key, "http", StringComparison.OrdinalIgnoreCase))
                {
                    fallback = value;
                }
            }
            if (fallback != null)
            {
                return ProxyRoute.TryParse(fallback, defaultPort);
            }
            return null;
        }

        /// <summary>
        /// 生成判定缓存的键：协议 + 主机
        /// </summary>
        private static string BuildCacheKey(string url, string host)
        {
            string scheme = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
            return scheme + "://" + host.ToLowerInvariant();
        }

        /// <summary>
        /// 判断错误是否表示 PAC 脚本暂时不可用（下载失败或执行出错）
        /// </summary>
        private static bool IsScriptUnavailableError(int errorCode)
        {
            return errorCode == ErrorUnableToDownloadScript
                || errorCode == ErrorBadAutoProxyScript
                || errorCode == ErrorAutoDetectionFailed
                || errorCode == ErrorTimeout
                || errorCode == ErrorNameNotResolved
                || errorCode == ErrorCannotConnect;
        }

        /// <summary>
        /// 把 WinHTTP 错误码转换为可读描述
        /// </summary>
        private static string DescribeWinHttpError(int errorCode)
        {
            switch (errorCode)
            {
                case ErrorUnableToDownloadScript:
                    return "无法下载 PAC 脚本（" + errorCode + "）";
                case ErrorBadAutoProxyScript:
                    return "PAC 脚本执行出错（" + errorCode + "）";
                case ErrorAutoDetectionFailed:
                    return "自动检测失败（" + errorCode + "）";
                case ErrorTimeout:
                    return "超时（" + errorCode + "）";
                case ErrorNameNotResolved:
                    return "域名无法解析（" + errorCode + "）";
                case ErrorCannotConnect:
                    return "无法连接（" + errorCode + "）";
                default:
                    return "错误码 " + errorCode;
            }
        }

        /// <summary>
        /// 读取系统分配的字符串并释放内存
        /// </summary>
        private static string TakeGlobalString(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
            {
                return null;
            }
            string value = Marshal.PtrToStringUni(pointer);
            NativeMethods.GlobalFree(pointer);
            return value;
        }
    }
}
