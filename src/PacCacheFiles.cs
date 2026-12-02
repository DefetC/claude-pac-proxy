using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudePacProxy
{
    /// <summary>
    /// PAC 本地缓存文件的读写（Windows 版与 macOS 版共用）：每个脚本地址对应一个文件，
    /// 文件名为地址（去掉首尾空白并转小写）的 SHA-1，保存在数据目录的 pac-cache 下
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class PacCacheFiles
    {
        /// <summary>
        /// 合法缓存文件名的格式（40 位十六进制 + .pac），防止读取缓存目录以外的文件
        /// </summary>
        private static readonly Regex CacheFileNamePattern = new Regex("^[0-9a-f]{40}\\.pac$", RegexOptions.Compiled);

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
        /// 脚本地址对应的缓存文件完整路径
        /// </summary>
        public static string GetCacheFilePath(string pacUrl)
        {
            // PAC 本地缓存文件扩展名
            return Path.Combine(CacheDirectory, ComputeHash(NormalizeKey(pacUrl)) + AppConstants.PacCacheFileExtension);
        }

        /// <summary>
        /// 获取缓存文件的保存时间；没有缓存时返回 null
        /// </summary>
        public static DateTime? GetCacheTime(string pacUrl)
        {
            if (string.IsNullOrWhiteSpace(pacUrl))
            {
                return null;
            }
            string path = GetCacheFilePath(pacUrl);
            if (!File.Exists(path))
            {
                return null;
            }
            return File.GetLastWriteTime(path);
        }

        /// <summary>
        /// 读取脚本地址对应的缓存内容；没有缓存时返回 null
        /// </summary>
        public static byte[] Read(string pacUrl)
        {
            if (string.IsNullOrWhiteSpace(pacUrl))
            {
                return null;
            }
            string path = GetCacheFilePath(pacUrl);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        /// <summary>
        /// 按文件名读取缓存（只允许格式合法的缓存文件名）；不存在时返回 null
        /// </summary>
        public static byte[] ReadByFileName(string fileName)
        {
            if (fileName == null || !CacheFileNamePattern.IsMatch(fileName))
            {
                return null;
            }
            string path = Path.Combine(CacheDirectory, fileName);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        /// <summary>
        /// 保存缓存：先写临时文件再替换，读取方不会读到写了一半的内容；返回缓存文件路径
        /// </summary>
        public static string Save(string pacUrl, byte[] content)
        {
            Directory.CreateDirectory(CacheDirectory);
            string path = GetCacheFilePath(pacUrl);
            string tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, content);
            if (File.Exists(path))
            {
                File.Replace(tempPath, path, null);
            }
            else
            {
                File.Move(tempPath, path);
            }
            return path;
        }

        /// <summary>
        /// 统一地址写法（去掉首尾空白并转小写），与地址记录的比较规则一致
        /// </summary>
        public static string NormalizeKey(string pacUrl)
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
