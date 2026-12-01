using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// PAC 本地缓存：在线 PAC 可用时在后台定期保存一份副本；在线 PAC 下载不到时，
    /// 通过本机缓存服务把副本交给 WinHTTP 执行（只保存最近一次下载成功且内容确实是 PAC 的版本）。
    /// 每个脚本地址对应一个缓存文件，文件名为地址（转小写）的 SHA-1。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/26
    /// </remarks>
    public class PacCacheStore : IDisposable
    {
        /// <summary>
        /// 合法缓存文件名的格式（40 位十六进制 + .pac），防止通过缓存服务读取其他文件
        /// </summary>
        private static readonly Regex CacheFileNamePattern = new Regex("^[0-9a-f]{40}\\.pac$", RegexOptions.Compiled);

        /// <summary>
        /// 保护刷新状态的锁
        /// </summary>
        private readonly object stateLock = new object();

        /// <summary>
        /// 每个脚本地址下一次可以刷新缓存的时间（键为转小写后的地址）
        /// </summary>
        private readonly Dictionary<string, DateTime> nextRefreshAt = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        /// <summary>
        /// 正在后台刷新的脚本地址（键为转小写后的地址）
        /// </summary>
        private readonly HashSet<string> refreshing = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 把缓存文件提供给 WinHTTP 的本机服务
        /// </summary>
        private readonly PacCacheServer server;

        /// <summary>
        /// 构造缓存
        /// </summary>
        public PacCacheStore()
        {
            server = new PacCacheServer(ReadCacheFile);
        }

        /// <summary>
        /// 缓存目录完整路径
        /// </summary>
        public static string CacheDirectory
        {
            get
            {
                // PAC 本地缓存目录名
                return Path.Combine(AppConstants.DataDirectory, AppConstants.PacCacheDirectoryName);
            }
        }

        /// <summary>
        /// 到期时在后台重新下载一份 PAC 保存为缓存（不阻塞调用方）
        /// </summary>
        public void RefreshIfDue(string pacUrl)
        {
            if (string.IsNullOrWhiteSpace(pacUrl))
            {
                return;
            }
            string key = NormalizeKey(pacUrl);
            lock (stateLock)
            {
                DateTime due;
                if (!nextRefreshAt.TryGetValue(key, out due))
                {
                    // 本次运行第一次遇到这个地址：已有缓存时按缓存文件的时间计算，没有缓存时立即刷新
                    DateTime? cachedAt = GetCacheTime(pacUrl);
                    // PAC 本地缓存的更新间隔
                    due = cachedAt.HasValue ? cachedAt.Value.AddMinutes(AppConstants.PacCacheRefreshMinutes) : DateTime.MinValue;
                    nextRefreshAt[key] = due;
                }
                if (due > DateTime.Now || refreshing.Contains(key))
                {
                    return;
                }
                refreshing.Add(key);
            }
            ThreadPool.QueueUserWorkItem(RefreshWorker, pacUrl.Trim());
        }

        /// <summary>
        /// 获取缓存副本的本机访问地址；没有缓存或缓存服务无法启动时返回 null
        /// </summary>
        public string GetLocalUrl(string pacUrl)
        {
            string path = GetCacheFilePath(pacUrl);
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
        /// 获取缓存文件的保存时间；没有缓存时返回 null
        /// </summary>
        public DateTime? GetCacheTime(string pacUrl)
        {
            string path = GetCacheFilePath(pacUrl);
            if (!File.Exists(path))
            {
                return null;
            }
            return File.GetLastWriteTime(path);
        }

        /// <summary>
        /// 停止缓存服务
        /// </summary>
        public void Dispose()
        {
            server.Dispose();
        }

        /// <summary>
        /// 后台线程：下载并保存缓存，按结果安排下一次刷新时间
        /// </summary>
        private void RefreshWorker(object state)
        {
            string pacUrl = (string)state;
            bool success = false;
            try
            {
                success = DownloadAndSave(pacUrl);
            }
            catch (Exception ex)
            {
                AppLogger.Error("更新 PAC 本地缓存失败（保留原有缓存）：" + pacUrl, ex);
            }
            string key = NormalizeKey(pacUrl);
            lock (stateLock)
            {
                refreshing.Remove(key);
                // 成功后按更新间隔、失败后按重试间隔安排下一次
                nextRefreshAt[key] = DateTime.Now.AddMinutes(success ? AppConstants.PacCacheRefreshMinutes : AppConstants.PacCacheRetryMinutes);
            }
        }

        /// <summary>
        /// 直连下载 PAC，确认内容是 PAC 脚本后替换缓存文件；内容不对时保留原有缓存
        /// </summary>
        private bool DownloadAndSave(string pacUrl)
        {
            int statusCode;
            byte[] content = PacDownloader.Download(pacUrl, out statusCode);
            if (!PacDownloader.LooksLikePac(content))
            {
                AppLogger.Warn("下载到的内容不是 PAC 脚本，保留原有缓存：" + pacUrl + "（HTTP " + statusCode + "，" + content.Length + " 字节）");
                return false;
            }
            Directory.CreateDirectory(CacheDirectory);
            string path = GetCacheFilePath(pacUrl);
            string tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, content);
            if (File.Exists(path))
            {
                // 原子替换，缓存服务读取时不会读到写了一半的文件
                File.Replace(tempPath, path, null);
            }
            else
            {
                File.Move(tempPath, path);
            }
            AppLogger.Info("已更新 PAC 本地缓存：" + pacUrl + " → " + path + "（" + content.Length + " 字节）");
            return true;
        }

        /// <summary>
        /// 缓存服务读取文件：只允许读取缓存目录下格式合法的缓存文件
        /// </summary>
        private byte[] ReadCacheFile(string fileName)
        {
            if (!CacheFileNamePattern.IsMatch(fileName))
            {
                return null;
            }
            string path = Path.Combine(CacheDirectory, fileName);
            if (!File.Exists(path))
            {
                return null;
            }
            return File.ReadAllBytes(path);
        }

        /// <summary>
        /// 脚本地址对应的缓存文件完整路径
        /// </summary>
        private static string GetCacheFilePath(string pacUrl)
        {
            // PAC 本地缓存文件扩展名
            return Path.Combine(CacheDirectory, ComputeHash(NormalizeKey(pacUrl)) + AppConstants.PacCacheFileExtension);
        }

        /// <summary>
        /// 统一地址写法（去掉首尾空白并转小写），与地址记录的比较规则一致
        /// </summary>
        private static string NormalizeKey(string pacUrl)
        {
            return pacUrl.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// 计算文本的 SHA-1（40 位小写十六进制）
        /// </summary>
        private static string ComputeHash(string text)
        {
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.UTF8.GetBytes(text));
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash)
                {
                    builder.Append(value.ToString("x2"));
                }
                return builder.ToString();
            }
        }
    }
}
