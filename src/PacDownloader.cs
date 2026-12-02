using System;
using System.IO;
using System.Net;

namespace ClaudePacProxy
{
    /// <summary>
    /// 直连下载 PAC 脚本（不经过任何代理），供“编辑脚本地址”窗口的测试与 PAC 本地缓存共用
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/26
    /// </remarks>
    public static class PacDownloader
    {
        /// <summary>
        /// 下载时每次读取的字节数
        /// </summary>
        private const int ReadChunkSize = 8192;

        /// <summary>
        /// 直连下载 PAC 脚本的原始内容；网络出错、服务器返回错误状态或内容超过上限时抛出异常
        /// </summary>
        /// <param name="url">PAC 脚本地址</param>
        /// <param name="statusCode">服务器返回的 HTTP 状态码</param>
        public static byte[] Download(string url, out int statusCode)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            // 直连，不经过任何代理（与 WinHTTP 执行 PAC 时的下载方式一致）
            request.Proxy = null;
            // PAC 下载超时时间
            request.Timeout = AppConstants.PacDownloadTimeoutMs;
            // PAC 下载超时时间（读取内容阶段）
            request.ReadWriteTimeout = AppConstants.PacDownloadTimeoutMs;
            // 发起网络请求时使用的 User-Agent
            request.UserAgent = AppConstants.UserAgent;
#if !NET
            // Windows：PAC 服务器要求 Windows 集成认证（NTLM/Kerberos）时自动使用当前登录用户，与 WinHTTP 下载 PAC 时的行为一致
            request.UseDefaultCredentials = true;
#endif
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                statusCode = (int)response.StatusCode;
                using (Stream stream = response.GetResponseStream())
                {
                    return ReadAllWithLimit(stream);
                }
            }
        }

        /// <summary>
        /// 把内容解码为文本（与浏览器一致：有 BOM 按 BOM，否则按 UTF-8）
        /// </summary>
        public static string DecodeText(byte[] content)
        {
            using (StreamReader reader = new StreamReader(new MemoryStream(content)))
            {
                return reader.ReadToEnd();
            }
        }

        /// <summary>
        /// 判断内容是否为 PAC 脚本（包含 FindProxyForURL 函数）
        /// </summary>
        public static bool LooksLikePac(byte[] content)
        {
            // PAC 脚本中必有的函数名
            return DecodeText(content).IndexOf(AppConstants.PacFunctionName, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 读取全部内容；超过 PAC 脚本的最大字节数时抛出异常，防止异常内容占满内存
        /// </summary>
        private static byte[] ReadAllWithLimit(Stream stream)
        {
            using (MemoryStream buffer = new MemoryStream())
            {
                byte[] chunk = new byte[ReadChunkSize];
                int read;
                while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    // PAC 脚本的最大字节数
                    if (buffer.Length > AppConstants.PacMaxBytes)
                    {
                        throw new InvalidDataException("内容超过 " + AppConstants.PacMaxBytes + " 字节，不像 PAC 脚本");
                    }
                }
                return buffer.ToArray();
            }
        }
    }
}
