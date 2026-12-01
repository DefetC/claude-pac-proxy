using System;

namespace ClaudePacProxy
{
    /// <summary>
    /// 一条路线：直连，或经由某个上游代理
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class ProxyRoute
    {
        /// <summary>
        /// 直连路线的文字表示
        /// </summary>
        private const string DirectText = "DIRECT";

        /// <summary>
        /// 构造路线
        /// </summary>
        private ProxyRoute(bool isDirect, string host, int port)
        {
            IsDirect = isDirect;
            Host = host;
            Port = port;
        }

        /// <summary>
        /// 是否直连
        /// </summary>
        public bool IsDirect { get; private set; }

        /// <summary>
        /// 上游代理主机（直连时为空）
        /// </summary>
        public string Host { get; private set; }

        /// <summary>
        /// 上游代理端口（直连时为 0）
        /// </summary>
        public int Port { get; private set; }

        /// <summary>
        /// 创建直连路线
        /// </summary>
        public static ProxyRoute Direct()
        {
            return new ProxyRoute(true, null, 0);
        }

        /// <summary>
        /// 创建上游代理路线
        /// </summary>
        public static ProxyRoute Proxy(string host, int port)
        {
            return new ProxyRoute(false, host, port);
        }

        /// <summary>
        /// 解析代理文本，支持 host:port、http=host:port、http://host:port 和 DIRECT；无法解析时返回空
        /// </summary>
        public static ProxyRoute TryParse(string text, int defaultPort)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            string value = text.Trim();
            int equals = value.IndexOf('=');
            if (equals >= 0)
            {
                // 去掉 http= 这类协议前缀
                value = value.Substring(equals + 1).Trim();
            }
            int scheme = value.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0)
            {
                // 去掉 http:// 这类协议头
                value = value.Substring(scheme + 3);
            }
            value = value.TrimEnd('/');
            if (value.Length == 0)
            {
                return null;
            }
            if (string.Equals(value, DirectText, StringComparison.OrdinalIgnoreCase))
            {
                return Direct();
            }
            string host;
            int port;
            if (!HostPortParser.TryParse(value, defaultPort, out host, out port))
            {
                return null;
            }
            return Proxy(host, port);
        }

        /// <summary>
        /// 路线的唯一键
        /// </summary>
        public string Key
        {
            get { return ToString(); }
        }

        /// <summary>
        /// 文字表示，例如 DIRECT 或 PROXY host:port
        /// </summary>
        public override string ToString()
        {
            if (IsDirect)
            {
                return DirectText;
            }
            return "PROXY " + HostPortParser.Format(Host, Port);
        }
    }
}
