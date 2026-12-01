using System;
using System.Collections.Generic;
using System.Net.Sockets;

namespace ClaudePacProxy
{
    /// <summary>
    /// 连接上游的结果：成功时包含连接与实际使用的路线，失败时包含各候选路线的错误
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class UpstreamConnection
    {
        /// <summary>
        /// 构造空结果
        /// </summary>
        public UpstreamConnection()
        {
            Errors = new List<string>();
        }

        /// <summary>
        /// 已建立的上游连接（失败时为空）
        /// </summary>
        public TcpClient Client { get; set; }

        /// <summary>
        /// 实际使用的路线
        /// </summary>
        public ProxyRoute Route { get; set; }

        /// <summary>
        /// 上游代理在隧道建立响应之后多发的字节（通常为空）
        /// </summary>
        public byte[] Leftover { get; set; }

        /// <summary>
        /// 各候选路线的失败原因
        /// </summary>
        public List<string> Errors { get; private set; }

        /// <summary>
        /// 是否连接成功
        /// </summary>
        public bool Success
        {
            get { return Client != null; }
        }
    }
}
