using System;

namespace ClaudePacProxy
{
    /// <summary>
    /// 一条路线：直连，或经由某个上游代理（HTTP 代理或 SOCKS 代理）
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
        /// HTTP 代理路线的文字前缀，例如“PROXY host:port”
        /// </summary>
        private const string HttpProxyPrefix = "PROXY ";

        /// <summary>
        /// SOCKS 代理路线的文字前缀，例如“SOCKS5 host:port”（本程序按 SOCKS5 协议连接）
        /// </summary>
        private const string SocksProxyPrefix = "SOCKS5 ";

        /// <summary>
        /// 构造路线
        /// </summary>
        private ProxyRoute(ProxyKind kind, string host, int port)
        {
            Kind = kind;
            Host = host;
            Port = port;
        }

        /// <summary>
        /// 路线类型
        /// </summary>
        public ProxyKind Kind { get; private set; }

        /// <summary>
        /// 是否直连
        /// </summary>
        public bool IsDirect
        {
            // 路线类型：直连
            get { return Kind == ProxyKind.Direct; }
        }

        /// <summary>
        /// 是否经 SOCKS 代理
        /// </summary>
        public bool IsSocks
        {
            // 路线类型：SOCKS 代理
            get { return Kind == ProxyKind.Socks; }
        }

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
            // 路线类型：直连
            return new ProxyRoute(ProxyKind.Direct, null, 0);
        }

        /// <summary>
        /// 创建 HTTP 代理路线
        /// </summary>
        public static ProxyRoute Proxy(string host, int port)
        {
            // 路线类型：HTTP 代理
            return new ProxyRoute(ProxyKind.Http, host, port);
        }

        /// <summary>
        /// 创建 SOCKS 代理路线
        /// </summary>
        public static ProxyRoute Socks(string host, int port)
        {
            // 路线类型：SOCKS 代理
            return new ProxyRoute(ProxyKind.Socks, host, port);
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
        /// 文字表示，例如 DIRECT、PROXY host:port 或 SOCKS5 host:port
        /// </summary>
        public override string ToString()
        {
            if (IsDirect)
            {
                return DirectText;
            }
            // SOCKS 代理与 HTTP 代理的文字前缀
            string prefix = IsSocks ? SocksProxyPrefix : HttpProxyPrefix;
            return prefix + HostPortParser.Format(Host, Port);
        }
    }
}
