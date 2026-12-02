using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace ClaudePacProxy
{
    /// <summary>
    /// SOCKS5 客户端握手（RFC 1928）：在已经连上 SOCKS 代理的连接上，请求代理去连接目标主机。
    /// 只支持“无需认证”方式；目标是域名时把域名原样交给代理解析（内网域名在本机解析不出来时也能用）。
    /// 握手成功后，这条连接就是通往目标主机的透明通道。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class Socks5Handshake
    {
        /// <summary>
        /// 协议版本号：SOCKS5
        /// </summary>
        private const byte Version = 0x05;

        /// <summary>
        /// 认证方式：无需认证
        /// </summary>
        private const byte MethodNoAuth = 0x00;

        /// <summary>
        /// 认证方式：代理不接受客户端提供的任何方式（通常表示代理要求用户名密码）
        /// </summary>
        private const byte MethodNoAcceptable = 0xFF;

        /// <summary>
        /// 命令：建立 TCP 连接
        /// </summary>
        private const byte CommandConnect = 0x01;

        /// <summary>
        /// 保留字段，固定为 0
        /// </summary>
        private const byte Reserved = 0x00;

        /// <summary>
        /// 地址类型：IPv4
        /// </summary>
        private const byte AddressIpv4 = 0x01;

        /// <summary>
        /// 地址类型：域名
        /// </summary>
        private const byte AddressDomain = 0x03;

        /// <summary>
        /// 地址类型：IPv6
        /// </summary>
        private const byte AddressIpv6 = 0x04;

        /// <summary>
        /// 应答码：成功
        /// </summary>
        private const byte ReplySucceeded = 0x00;

        /// <summary>
        /// 域名最大长度（协议用一个字节表示长度）
        /// </summary>
        private const int MaxDomainLength = 255;

        /// <summary>
        /// IPv4 地址字节数
        /// </summary>
        private const int Ipv4Length = 4;

        /// <summary>
        /// IPv6 地址字节数
        /// </summary>
        private const int Ipv6Length = 16;

        /// <summary>
        /// 端口字节数
        /// </summary>
        private const int PortLength = 2;

        /// <summary>
        /// 认证方式选择应答的字节数：版本号 + 选中的方式
        /// </summary>
        private const int MethodReplyLength = 2;

        /// <summary>
        /// 连接应答的固定头部字节数：版本号 + 应答码 + 保留字段 + 地址类型
        /// </summary>
        private const int ReplyHeadLength = 4;

        /// <summary>
        /// 应答码对应的说明，下标即应答码（RFC 1928 第 6 节）
        /// </summary>
        private static readonly string[] ReplyMessages = new string[]
        {
            // 0x00：成功
            "成功",
            // 0x01：代理服务器一般性故障
            "代理服务器内部错误",
            // 0x02：代理规则不允许这次连接
            "代理规则不允许连接",
            // 0x03：网络不可达
            "网络不可达",
            // 0x04：目标主机不可达
            "目标主机不可达",
            // 0x05：目标拒绝连接
            "目标拒绝连接",
            // 0x06：TTL 过期
            "TTL 过期",
            // 0x07：代理不支持该命令
            "代理不支持 CONNECT 命令",
            // 0x08：代理不支持该地址类型
            "代理不支持该地址类型"
        };

        /// <summary>
        /// 请求 SOCKS5 代理连接目标主机；失败或超时时抛出异常
        /// </summary>
        /// <param name="stream">已连上 SOCKS 代理的连接</param>
        /// <param name="host">目标主机（域名或 IP）</param>
        /// <param name="port">目标端口</param>
        public static async Task ConnectAsync(Stream stream, string host, int port)
        {
            Task handshake = HandshakeAsync(stream, host, port);
            // 等待 SOCKS 代理完成握手的超时时间
            Task finished = await Task.WhenAny(handshake, Task.Delay(AppConstants.ConnectTimeoutMs));
            if (finished != handshake)
            {
                TaskHelper.ObserveFault(handshake);
                throw new TimeoutException("SOCKS5 代理响应超时");
            }
            await handshake;
        }

        /// <summary>
        /// 握手三步：协商认证方式、请求连接目标、读取应答
        /// </summary>
        private static async Task HandshakeAsync(Stream stream, string host, int port)
        {
            // 第一步：只提供“无需认证”一种方式
            byte[] greeting = new byte[] { Version, 1, MethodNoAuth };
            await stream.WriteAsync(greeting, 0, greeting.Length);
            byte[] choice = await ReadExactAsync(stream, MethodReplyLength);
            EnsureVersion(choice[0]);
            if (choice[1] != MethodNoAuth)
            {
                throw new IOException(DescribeMethodRejected(choice[1]));
            }

            // 第二步：请求连接目标
            byte[] request = BuildConnectRequest(host, port);
            await stream.WriteAsync(request, 0, request.Length);

            // 第三步：读取应答头，成功后读完代理回报的绑定地址与端口，之后的数据都属于目标连接
            byte[] reply = await ReadExactAsync(stream, ReplyHeadLength);
            EnsureVersion(reply[0]);
            if (reply[1] != ReplySucceeded)
            {
                throw new IOException("SOCKS5 代理无法连接 " + HostPortParser.Format(host, port) + "：" + DescribeReply(reply[1]));
            }
            int addressLength = await ReadBoundAddressLengthAsync(stream, reply[3]);
            await ReadExactAsync(stream, addressLength + PortLength);
        }

        /// <summary>
        /// 生成连接请求：版本号、命令、保留字段、地址类型、目标地址、目标端口（网络字节序）
        /// </summary>
        private static byte[] BuildConnectRequest(string host, int port)
        {
            byte addressType;
            byte[] address = EncodeAddress(host, out addressType);
            byte[] request = new byte[ReplyHeadLength + address.Length + PortLength];
            request[0] = Version;
            request[1] = CommandConnect;
            request[2] = Reserved;
            request[3] = addressType;
            Buffer.BlockCopy(address, 0, request, ReplyHeadLength, address.Length);
            // 端口按网络字节序（高位在前）写入
            request[request.Length - 2] = (byte)((port >> 8) & 0xFF);
            request[request.Length - 1] = (byte)(port & 0xFF);
            return request;
        }

        /// <summary>
        /// 编码目标地址：IP 按字节写入；域名写成“长度 + ASCII 字节”，交给代理解析
        /// </summary>
        private static byte[] EncodeAddress(string host, out byte addressType)
        {
            IPAddress literal;
            if (IPAddress.TryParse(host, out literal))
            {
                // 地址类型：IPv6 或 IPv4
                addressType = literal.AddressFamily == AddressFamily.InterNetworkV6 ? AddressIpv6 : AddressIpv4;
                return literal.GetAddressBytes();
            }
            string ascii = host;
            if (!IsAscii(host))
            {
                // 含非 ASCII 字符的域名转成国际化域名的 ASCII 形式
                ascii = new IdnMapping().GetAscii(host);
            }
            // 域名最大长度
            if (ascii.Length == 0 || ascii.Length > MaxDomainLength)
            {
                throw new IOException("域名长度不符合 SOCKS5 要求：" + host);
            }
            byte[] name = Encoding.ASCII.GetBytes(ascii);
            byte[] address = new byte[name.Length + 1];
            address[0] = (byte)name.Length;
            Buffer.BlockCopy(name, 0, address, 1, name.Length);
            // 地址类型：域名
            addressType = AddressDomain;
            return address;
        }

        /// <summary>
        /// 根据应答中的地址类型，取得绑定地址的字节数（域名类型需要先读一个长度字节）
        /// </summary>
        private static async Task<int> ReadBoundAddressLengthAsync(Stream stream, byte addressType)
        {
            switch (addressType)
            {
                // 地址类型：IPv4
                case AddressIpv4:
                    return Ipv4Length;
                // 地址类型：IPv6
                case AddressIpv6:
                    return Ipv6Length;
                // 地址类型：域名
                case AddressDomain:
                    byte[] length = await ReadExactAsync(stream, 1);
                    return length[0];
                default:
                    throw new IOException("SOCKS5 代理返回了无法识别的地址类型：" + addressType);
            }
        }

        /// <summary>
        /// 读取指定字节数；连接提前关闭时抛出异常
        /// </summary>
        private static async Task<byte[]> ReadExactAsync(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = await stream.ReadAsync(buffer, offset, count - offset);
                if (read <= 0)
                {
                    throw new IOException("SOCKS5 代理关闭了连接（握手未完成）");
                }
                offset += read;
            }
            return buffer;
        }

        /// <summary>
        /// 检查版本号，不是 SOCKS5 时抛出异常
        /// </summary>
        private static void EnsureVersion(byte version)
        {
            if (version != Version)
            {
                throw new IOException("对方不是 SOCKS5 代理（应答版本号 " + version + "）");
            }
        }

        /// <summary>
        /// 代理没有接受“无需认证”时的说明
        /// </summary>
        private static string DescribeMethodRejected(byte method)
        {
            // 认证方式：代理不接受客户端提供的任何方式
            if (method == MethodNoAcceptable)
            {
                return "SOCKS5 代理要求认证（例如用户名密码），本程序只支持无需认证的 SOCKS5 代理";
            }
            return "SOCKS5 代理选择了本程序不支持的认证方式（0x" + method.ToString("X2") + "）";
        }

        /// <summary>
        /// 应答码转成说明
        /// </summary>
        private static string DescribeReply(byte code)
        {
            if (code < ReplyMessages.Length)
            {
                return ReplyMessages[code] + "（0x" + code.ToString("X2") + "）";
            }
            return "未知应答码 0x" + code.ToString("X2");
        }

        /// <summary>
        /// 判断字符串是否只包含 ASCII 字符
        /// </summary>
        private static bool IsAscii(string text)
        {
            foreach (char c in text)
            {
                // ASCII 字符的最大值
                if (c > 0x7F)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
