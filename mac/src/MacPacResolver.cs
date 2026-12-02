using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS 版路线判定：只支持“固定脚本地址”（不读取系统代理设置）。
    /// 自己下载 PAC 脚本交给 CFNetwork 执行；在线地址下载不到或执行出错时，可改用本地缓存的上一份脚本；
    /// 都不可用时返回“PAC 走不通”的结果，由本地代理按“阻止连接”开关决定阻止还是直连。
    /// 判定结果按“地址 + 主机”缓存一段时间，减少重复执行。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public class MacPacResolver : IRouteResolver
    {
        /// <summary>
        /// 判定来源：在线下载的固定地址脚本
        /// </summary>
        public const string SourceOnline = "固定PAC";

        /// <summary>
        /// 判定来源：本地缓存的脚本
        /// </summary>
        public const string SourceCache = "PAC缓存";

        /// <summary>
        /// 执行 PAC 的引擎
        /// </summary>
        private readonly CfNetworkPacEvaluator evaluator;

        /// <summary>
        /// 保护脚本与状态的锁（下载脚本时持有，同一时间只下载一次）
        /// </summary>
        private readonly object scriptLock = new object();

        /// <summary>
        /// 保护判定缓存的锁
        /// </summary>
        private readonly object routeLock = new object();

        /// <summary>
        /// 判定结果缓存：键为“脚本地址|主机|协议”，值为过期时间与结果
        /// </summary>
        private readonly Dictionary<string, Tuple<DateTime, ResolveResult>> routeCache = new Dictionary<string, Tuple<DateTime, ResolveResult>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 当前使用的脚本地址
        /// </summary>
        private string pacUrl;

        /// <summary>
        /// 是否允许使用本地缓存
        /// </summary>
        private bool cacheEnabled = true;

        /// <summary>
        /// 最近一次在线下载成功的脚本内容
        /// </summary>
        private string onlineScript;

        /// <summary>
        /// 在线脚本的下载时间
        /// </summary>
        private DateTime onlineScriptAt = DateTime.MinValue;

        /// <summary>
        /// 在线地址下载失败后，在此之前不再重试
        /// </summary>
        private DateTime onlineRetryAfter = DateTime.MinValue;

        /// <summary>
        /// 最近一次 PAC 错误
        /// </summary>
        private string lastPacError;

        /// <summary>
        /// 最近一次 PAC 错误的时间
        /// </summary>
        private DateTime lastPacErrorAt = DateTime.MinValue;

        /// <summary>
        /// 最近一次改用本地缓存的时间
        /// </summary>
        private DateTime lastCacheUsedAt = DateTime.MinValue;

        /// <summary>
        /// 本段连续使用缓存期间是否已经记过日志
        /// </summary>
        private bool cacheFallbackLogged;

        /// <summary>
        /// 构造判定器
        /// </summary>
        public MacPacResolver(CfNetworkPacEvaluator evaluator)
        {
            this.evaluator = evaluator;
        }

        /// <summary>
        /// 当前使用的脚本地址
        /// </summary>
        public string PacUrl
        {
            get
            {
                lock (scriptLock)
                {
                    return pacUrl;
                }
            }
        }

        /// <summary>
        /// 最近一次 PAC 错误（用于状态显示）
        /// </summary>
        public string LastPacError
        {
            get
            {
                lock (scriptLock)
                {
                    return lastPacError;
                }
            }
        }

        /// <summary>
        /// 最近一段时间内 PAC 是否失败过（在线地址与本地缓存都不可用）
        /// </summary>
        public bool PacRecentlyFailed
        {
            get
            {
                lock (scriptLock)
                {
                    // 判断 PAC“最近失败”的时间窗口
                    return lastPacErrorAt > DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                }
            }
        }

        /// <summary>
        /// 最近一段时间内是否改用过本地缓存
        /// </summary>
        public bool PacCacheRecentlyUsed
        {
            get
            {
                lock (scriptLock)
                {
                    // 判断 PAC“最近失败”的时间窗口
                    return lastCacheUsedAt > DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                }
            }
        }

        /// <summary>
        /// 更新脚本地址与缓存开关；有变化时清空已下载的脚本与判定缓存
        /// </summary>
        public void UpdateOptions(string newPacUrl, bool newCacheEnabled)
        {
            string normalized = string.IsNullOrWhiteSpace(newPacUrl) ? null : newPacUrl.Trim();
            lock (scriptLock)
            {
                if (string.Equals(pacUrl, normalized, StringComparison.OrdinalIgnoreCase) && cacheEnabled == newCacheEnabled)
                {
                    return;
                }
                pacUrl = normalized;
                cacheEnabled = newCacheEnabled;
                onlineScript = null;
                onlineScriptAt = DateTime.MinValue;
                onlineRetryAfter = DateTime.MinValue;
                lastPacError = null;
                lastPacErrorAt = DateTime.MinValue;
                lastCacheUsedAt = DateTime.MinValue;
                cacheFallbackLogged = false;
            }
            ClearRouteCache();
            AppLogger.Info("Claude 分流规则：固定 PAC 地址 " + (normalized ?? "（未设置）") + "，本地缓存" + (newCacheEnabled ? "开启" : "关闭"));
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
            string currentUrl = PacUrl;
            if (currentUrl == null)
            {
                return ResolveResult.PacUnavailableBecause("未设置PAC地址");
            }
            string cacheKey = currentUrl + "|" + host + "|" + (url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ? "https" : "http");
            lock (routeLock)
            {
                Tuple<DateTime, ResolveResult> cached;
                if (routeCache.TryGetValue(cacheKey, out cached) && cached.Item1 > DateTime.Now)
                {
                    return cached.Item2;
                }
            }
            bool failed;
            ResolveResult result = Compute(currentUrl, url, out failed);
            lock (routeLock)
            {
                // 缓存条目过多时整体清空，防止无限增长
                if (routeCache.Count >= AppConstants.RouteCacheMaxEntries)
                {
                    routeCache.Clear();
                }
                // PAC 判定结果的缓存时间；PAC 不可用时只短暂缓存
                int seconds = failed ? AppConstants.RouteFailureCacheSeconds : AppConstants.RouteCacheSeconds;
                routeCache[cacheKey] = Tuple.Create(DateTime.Now.AddSeconds(seconds), result);
            }
            return result;
        }

        /// <summary>
        /// 清空判定缓存（配置变化或需要立即重新判定时调用）
        /// </summary>
        public void ClearRouteCache()
        {
            lock (routeLock)
            {
                routeCache.Clear();
            }
        }

        /// <summary>
        /// 先用在线脚本执行，失败时按开关改用本地缓存；都不可用时返回“PAC不可用”
        /// </summary>
        private ResolveResult Compute(string currentUrl, string url, out bool failed)
        {
            failed = false;
            string onlineError;
            string script = GetOnlineScript(currentUrl, out onlineError);
            string error;
            string skipped;
            if (script != null)
            {
                List<ProxyRoute> routes = evaluator.Evaluate(script, url, out skipped, out error);
                if (routes != null)
                {
                    EndCacheFallback();
                    // 一条可用路线都没有时按“PAC 走不通”处理
                    return ResolveResult.FromPacRoutes(routes, SourceOnline, skipped);
                }
                onlineError = error;
            }
            bool useCache;
            lock (scriptLock)
            {
                useCache = cacheEnabled;
            }
            if (useCache)
            {
                byte[] cached = PacCacheFiles.Read(currentUrl);
                if (cached != null)
                {
                    List<ProxyRoute> routes = evaluator.Evaluate(PacDownloader.DecodeText(cached), url, out skipped, out error);
                    if (routes != null)
                    {
                        RecordCacheFallback(currentUrl, onlineError);
                        // 一条可用路线都没有时按“PAC 走不通”处理
                        return ResolveResult.FromPacRoutes(routes, SourceCache, skipped);
                    }
                    onlineError += "；本地缓存也无法执行：" + error;
                }
                else
                {
                    onlineError += "（本地没有可用的缓存）";
                }
            }
            RecordPacError(onlineError);
            failed = true;
            return ResolveResult.PacUnavailableBecause("PAC不可用");
        }

        /// <summary>
        /// 取得在线脚本：未下载或已过刷新间隔时重新下载（失败后一段时间内不再重试）；下载成功时按开关保存本地缓存
        /// </summary>
        private string GetOnlineScript(string currentUrl, out string error)
        {
            lock (scriptLock)
            {
                DateTime now = DateTime.Now;
                // 在线 PAC 脚本的重新下载间隔
                if (onlineScript != null && onlineScriptAt > now.AddMinutes(-MacConstants.PacScriptRefreshMinutes))
                {
                    error = null;
                    return onlineScript;
                }
                if (now < onlineRetryAfter)
                {
                    error = "PAC 地址暂不可用（" + (lastPacError ?? "下载失败") + "），" + (int)(onlineRetryAfter - now).TotalSeconds + " 秒后重试";
                    return null;
                }
                try
                {
                    int statusCode;
                    byte[] content = PacDownloader.Download(currentUrl, out statusCode);
                    if (!PacDownloader.LooksLikePac(content))
                    {
                        throw new InvalidOperationException("下载到的内容不是 PAC 脚本（HTTP " + statusCode + "，" + content.Length + " 字节）");
                    }
                    onlineScript = PacDownloader.DecodeText(content);
                    onlineScriptAt = now;
                    if (cacheEnabled)
                    {
                        SaveCache(currentUrl, content);
                    }
                    error = null;
                    return onlineScript;
                }
                catch (Exception ex)
                {
                    // PAC 下载失败后，再次尝试下载前的等待时间
                    onlineRetryAfter = now.AddSeconds(AppConstants.PacRetrySeconds);
                    onlineScript = null;
                    error = "下载 PAC 失败：" + ex.GetBaseException().Message;
                    return null;
                }
            }
        }

        /// <summary>
        /// 保存本地缓存；内容与已有缓存相同时不重写，失败只记日志
        /// </summary>
        private static void SaveCache(string currentUrl, byte[] content)
        {
            try
            {
                byte[] existing = PacCacheFiles.Read(currentUrl);
                if (existing != null && existing.AsSpan().SequenceEqual(content))
                {
                    return;
                }
                string path = PacCacheFiles.Save(currentUrl, content);
                AppLogger.Info("已更新 PAC 本地缓存：" + currentUrl + " → " + path + "（" + content.Length + " 字节）");
            }
            catch (Exception ex)
            {
                AppLogger.Error("更新 PAC 本地缓存失败（保留原有缓存）：" + currentUrl, ex);
            }
        }

        /// <summary>
        /// 记录 PAC 错误；同样的错误一分钟内只记一次日志
        /// </summary>
        private void RecordPacError(string error)
        {
            bool shouldLog;
            lock (scriptLock)
            {
                // 判断 PAC“最近失败”的时间窗口
                shouldLog = !string.Equals(error, lastPacError, StringComparison.Ordinal)
                    || lastPacErrorAt < DateTime.Now.AddSeconds(-AppConstants.PacHealthWindowSeconds);
                lastPacError = error;
                lastPacErrorAt = DateTime.Now;
            }
            if (shouldLog)
            {
                AppLogger.Warn("PAC 不可用：" + error);
            }
        }

        /// <summary>
        /// 记录改用本地缓存；同一段连续使用期间只记一次日志
        /// </summary>
        private void RecordCacheFallback(string currentUrl, string reason)
        {
            bool shouldLog;
            lock (scriptLock)
            {
                lastCacheUsedAt = DateTime.Now;
                shouldLog = !cacheFallbackLogged;
                cacheFallbackLogged = true;
            }
            if (shouldLog)
            {
                DateTime? savedAt = PacCacheFiles.GetCacheTime(currentUrl);
                AppLogger.Warn(reason + "；已改用本地缓存（保存于 " + (savedAt.HasValue ? savedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "未知时间") + "）");
            }
        }

        /// <summary>
        /// 在线脚本恢复可用，结束本段“使用缓存”
        /// </summary>
        private void EndCacheFallback()
        {
            lock (scriptLock)
            {
                cacheFallbackLogged = false;
            }
        }
    }
}
