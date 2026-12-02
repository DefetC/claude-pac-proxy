namespace ClaudePacProxy
{
    /// <summary>
    /// 路线类型：直连、HTTP 代理或 SOCKS 代理
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public enum ProxyKind
    {
        /// <summary>
        /// 直连目标服务器
        /// </summary>
        Direct,

        /// <summary>
        /// HTTP 代理（HTTPS 请求用 CONNECT 建立隧道，普通 HTTP 请求直接转发绝对地址）
        /// </summary>
        Http,

        /// <summary>
        /// SOCKS 代理（本程序按 SOCKS5 协议、不带认证连接，目标域名交给代理解析）
        /// </summary>
        Socks
    }
}
