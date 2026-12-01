using System;

namespace ClaudePacProxy
{
    /// <summary>
    /// 主机与端口的解析、格式化工具（支持 IPv6 方括号写法）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class HostPortParser
    {
        /// <summary>
        /// 合法端口的最大值
        /// </summary>
        private const int MaxPort = 65535;

        /// <summary>
        /// 解析“主机:端口”，缺少端口时使用默认端口
        /// </summary>
        public static bool TryParse(string text, int defaultPort, out string host, out int port)
        {
            host = null;
            port = defaultPort;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            string value = text.Trim();
            // IPv6 方括号写法：[地址]:端口
            if (value.StartsWith("[", StringComparison.Ordinal))
            {
                int close = value.IndexOf(']');
                if (close < 0)
                {
                    return false;
                }
                host = value.Substring(1, close - 1);
                string rest = value.Substring(close + 1);
                if (rest.Length == 0)
                {
                    return host.Length > 0;
                }
                if (!rest.StartsWith(":", StringComparison.Ordinal))
                {
                    return false;
                }
                return TryParsePort(rest.Substring(1), out port);
            }
            int firstColon = value.IndexOf(':');
            int lastColon = value.LastIndexOf(':');
            // 只有一个冒号时才视为“主机:端口”，多个冒号说明是未加括号的 IPv6 地址
            if (firstColon > 0 && firstColon == lastColon)
            {
                host = value.Substring(0, firstColon);
                return TryParsePort(value.Substring(firstColon + 1), out port);
            }
            host = value;
            return true;
        }

        /// <summary>
        /// 格式化为“主机:端口”（IPv6 地址加方括号）
        /// </summary>
        public static string Format(string host, int port)
        {
            return FormatHostForUrl(host) + ":" + port;
        }

        /// <summary>
        /// 格式化主机名，使其可以放进 URL（IPv6 地址加方括号）
        /// </summary>
        public static string FormatHostForUrl(string host)
        {
            if (host.IndexOf(':') >= 0)
            {
                return "[" + host + "]";
            }
            return host;
        }

        /// <summary>
        /// 判断是否为本机地址
        /// </summary>
        public static bool IsLoopback(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return false;
            }
            string value = host.Trim('[', ']').ToLowerInvariant();
            return value == "localhost" || value == "::1" || value.StartsWith("127.", StringComparison.Ordinal);
        }

        /// <summary>
        /// 解析端口号
        /// </summary>
        private static bool TryParsePort(string text, out int port)
        {
            if (!int.TryParse(text, out port))
            {
                return false;
            }
            // 端口必须在 1 到 65535 之间
            return port > 0 && port <= MaxPort;
        }
    }
}
