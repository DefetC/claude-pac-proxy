using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace ClaudePacProxy
{
    /// <summary>
    /// PAC 脚本的下载、本地缓存与本机提供（Windows）：
    /// 程序自己直连下载 PAC（下载失败后一段时间内不再重试），在末尾追加 PacScriptWrapper 的包装代码
    /// （把 WinHTTP 不认得的 SOCKS4、SOCKS5 写法改成 SOCKS），再通过本机服务把包装后的脚本交给 WinHTTP 执行
    /// （WinHTTP 只能执行网址上的 PAC，不能直接接收脚本内容）。
    /// 在线脚本下载成功且开启了本地缓存时保存一份副本；在线地址下载不到时，改用缓存副本（同样包装后提供）。
    /// 本机地址带内容版本号：内容不变时地址不变（WinHTTP 复用已编译的脚本），内容变化时地址随之变化（避开 WinHTTP 按地址的缓存）。
    /// 每个脚本地址对应一个缓存文件，文件名为地址（转小写）的 SHA-1。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/26
    /// </remarks>
    public class PacCacheStore : IDisposable
    {
        /// <summary>
        /// 在线脚本在本机服务中的文件名前缀（与缓存文件名区分）
        /// </summary>
        private const string OnlineFilePrefix = "online-";

        /// <summary>
        /// 保护在线脚本状态的锁（下载时持有，同一时间只下载一次）
        /// </summary>
        private readonly object downloadLock = new object();

        /// <summary>
        /// 保护本机服务内容表的锁
        /// </summary>
        private readonly object servedLock = new object();

        /// <summary>
        /// 在线脚本的本机地址：键为转小写后的脚本地址
        /// </summary>
        private readonly Dictionary<string, string> onlineUrls = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// 在线脚本的下载时间：键为转小写后的脚本地址
        /// </summary>
        private readonly Dictionary<string, DateTime> onlineFetchedAt = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        /// <summary>
        /// 下载失败后，在此之前不再重试：键为转小写后的脚本地址
        /// </summary>
        private readonly Dictionary<string, DateTime> onlineRetryAfter = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        /// <summary>
        /// 最近一次下载失败的原因：键为转小写后的脚本地址
        /// </summary>
        private readonly Dictionary<string, string> onlineErrors = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// 本机服务提供的在线脚本：键为文件名，值为包装后的内容
        /// </summary>
        private readonly Dictionary<string, byte[]> servedOnline = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 把包装后的脚本提供给 WinHTTP 的本机服务
        /// </summary>
        private readonly PacCacheServer server;

        /// <summary>
        /// 构造缓存
        /// </summary>
        public PacCacheStore()
        {
            server = new PacCacheServer(ReadServedFile);
        }

        /// <summary>
        /// 缓存目录完整路径
        /// </summary>
        public static string CacheDirectory
        {
            get
            {
                // PAC 本地缓存目录
                return PacCacheFiles.CacheDirectory;
            }
        }

        /// <summary>
        /// 取得在线脚本（包装后）的本机地址：未下载或已过刷新间隔时直连下载，下载失败后一段时间内直接返回失败。
        /// 下载成功且 saveCache 为 true 时，内容有变化就更新本地缓存
        /// </summary>
        /// <param name="pacUrl">脚本地址</param>
        /// <param name="saveCache">是否保存本地缓存</param>
        /// <param name="error">失败原因</param>
        public string GetOnlineUrl(string pacUrl, bool saveCache, out string error)
        {
            string trimmedUrl = pacUrl.Trim();
            string key = PacCacheFiles.NormalizeKey(trimmedUrl);
            lock (downloadLock)
            {
                DateTime now = DateTime.Now;
                string localUrl;
                DateTime fetchedAt;
                // 在线 PAC 脚本的重新下载间隔
                if (onlineUrls.TryGetValue(key, out localUrl) && onlineFetchedAt.TryGetValue(key, out fetchedAt)
                    && fetchedAt > now.AddMinutes(-AppConstants.PacScriptRefreshMinutes))
                {
                    error = null;
                    return localUrl;
                }
                DateTime retryAfter;
                if (onlineRetryAfter.TryGetValue(key, out retryAfter) && now < retryAfter)
                {
                    string lastError;
                    onlineErrors.TryGetValue(key, out lastError);
                    error = "PAC 地址暂不可用（" + (lastError ?? "下载失败") + "），" + (int)Math.Ceiling((retryAfter - now).TotalSeconds) + " 秒后重试";
                    return null;
                }
                byte[] content;
                if (!TryDownload(trimmedUrl, out content, out error))
                {
                    // PAC 下载失败后，再次尝试下载前的等待时间
                    onlineRetryAfter[key] = now.AddSeconds(AppConstants.PacRetrySeconds);
                    onlineErrors[key] = error;
                    ForgetOnline(key, trimmedUrl);
                    return null;
                }
                if (saveCache)
                {
                    SaveCacheIfChanged(trimmedUrl, content);
                }
                if (!server.EnsureStarted())
                {
                    error = "PAC 本机服务无法启动";
                    return null;
                }
                string fileName = OnlineFileName(trimmedUrl);
                lock (servedLock)
                {
                    servedOnline[fileName] = PacScriptWrapper.WrapBytes(content);
                }
                localUrl = server.BuildUrl(fileName, ComputeVersion(content));
                onlineUrls[key] = localUrl;
                onlineFetchedAt[key] = now;
                onlineRetryAfter.Remove(key);
                onlineErrors.Remove(key);
                error = null;
                return localUrl;
            }
        }

        /// <summary>
        /// 获取缓存副本（包装后）的本机地址；没有缓存或本机服务无法启动时返回 null
        /// </summary>
        public string GetLocalUrl(string pacUrl)
        {
            string path = PacCacheFiles.GetCacheFilePath(pacUrl);
            if (!File.Exists(path))
            {
                return null;
            }
            if (!server.EnsureStarted())
            {
                return null;
            }
            return server.BuildUrl(Path.GetFileName(path), File.GetLastWriteTimeUtc(path).Ticks);
        }

        /// <summary>
        /// 忘掉已下载的在线脚本与失败记录，下一次使用时重新下载（设置变化或手动刷新时调用）
        /// </summary>
        public void ForgetOnlineScripts()
        {
            lock (downloadLock)
            {
                onlineUrls.Clear();
                onlineFetchedAt.Clear();
                onlineRetryAfter.Clear();
                onlineErrors.Clear();
            }
            lock (servedLock)
            {
                servedOnline.Clear();
            }
        }

        /// <summary>
        /// 获取缓存文件的保存时间；没有缓存时返回 null
        /// </summary>
        public DateTime? GetCacheTime(string pacUrl)
        {
            return PacCacheFiles.GetCacheTime(pacUrl);
        }

        /// <summary>
        /// 停止本机服务
        /// </summary>
        public void Dispose()
        {
            server.Dispose();
        }

        /// <summary>
        /// 直连下载 PAC，确认内容是 PAC 脚本；失败时给出原因
        /// </summary>
        private static bool TryDownload(string pacUrl, out byte[] content, out string error)
        {
            content = null;
            try
            {
                int statusCode;
                byte[] downloaded = PacDownloader.Download(pacUrl, out statusCode);
                if (!PacDownloader.LooksLikePac(downloaded))
                {
                    error = "下载到的内容不是 PAC 脚本（HTTP " + statusCode + "，" + downloaded.Length + " 字节）";
                    return false;
                }
                content = downloaded;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error("下载 PAC 失败：" + pacUrl, ex);
                error = "下载 PAC 失败：" + ex.GetBaseException().Message;
                return false;
            }
        }

        /// <summary>
        /// 内容与已有缓存不同时更新本地缓存；失败只记日志，保留原有缓存
        /// </summary>
        private static void SaveCacheIfChanged(string pacUrl, byte[] content)
        {
            try
            {
                byte[] existing = PacCacheFiles.Read(pacUrl);
                if (existing != null && SameBytes(existing, content))
                {
                    return;
                }
                string path = PacCacheFiles.Save(pacUrl, content);
                AppLogger.Info("已更新 PAC 本地缓存：" + pacUrl + " → " + path + "（" + content.Length + " 字节）");
            }
            catch (Exception ex)
            {
                AppLogger.Error("更新 PAC 本地缓存失败（保留原有缓存）：" + pacUrl, ex);
            }
        }

        /// <summary>
        /// 下载失败时忘掉这个地址已下载的在线脚本（之后改用本地缓存）
        /// </summary>
        private void ForgetOnline(string key, string pacUrl)
        {
            onlineUrls.Remove(key);
            onlineFetchedAt.Remove(key);
            lock (servedLock)
            {
                servedOnline.Remove(OnlineFileName(pacUrl));
            }
        }

        /// <summary>
        /// 本机服务读取文件：先找在线脚本，再找缓存目录下格式合法的缓存文件；返回包装后的内容
        /// </summary>
        private byte[] ReadServedFile(string fileName)
        {
            lock (servedLock)
            {
                byte[] online;
                if (servedOnline.TryGetValue(fileName, out online))
                {
                    return online;
                }
            }
            byte[] cached = PacCacheFiles.ReadByFileName(fileName);
            return cached == null ? null : PacScriptWrapper.WrapBytes(cached);
        }

        /// <summary>
        /// 在线脚本在本机服务中的文件名：前缀 + 缓存文件名（地址的 SHA-1）
        /// </summary>
        private static string OnlineFileName(string pacUrl)
        {
            return OnlineFilePrefix + Path.GetFileName(PacCacheFiles.GetCacheFilePath(pacUrl));
        }

        /// <summary>
        /// 由内容计算版本号（SHA-1 的前 8 个字节）：内容不变时版本号不变
        /// </summary>
        private static long ComputeVersion(byte[] content)
        {
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(content);
                // 去掉符号位，保证是非负数
                return BitConverter.ToInt64(hash, 0) & long.MaxValue;
            }
        }

        /// <summary>
        /// 判断两段内容是否完全相同
        /// </summary>
        private static bool SameBytes(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }
            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }
            return true;
        }
    }
}
