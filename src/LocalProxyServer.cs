using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace ClaudePacProxy
{
    /// <summary>
    /// 本地 HTTP 代理：对每个请求调用 PacResolver 判定路线，再直连或经上游代理转发。
    /// 支持 HTTPS 隧道（CONNECT）与普通 HTTP 请求。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class LocalProxyServer
    {
        /// <summary>
        /// HTTP 方法：建立隧道
        /// </summary>
        private const string MethodConnect = "CONNECT";

        /// <summary>
        /// 普通 HTTP 请求的绝对地址前缀
        /// </summary>
        private const string HttpUrlPrefix = "http://";

        /// <summary>
        /// 隧道建立成功的状态码
        /// </summary>
        private const int StatusOk = 200;

        /// <summary>
        /// 需要在转发时移除的逐跳请求头
        /// </summary>
        private static readonly string[] HopByHopHeaders = new string[]
        {
            "Proxy-Connection",
            "Connection",
            "Keep-Alive",
            "Proxy-Authorization"
        };

        /// <summary>
        /// 路线判定器
        /// </summary>
        private readonly IRouteResolver resolver;

        /// <summary>
        /// 运行统计
        /// </summary>
        private readonly ProxyStats stats;

        /// <summary>
        /// 读取“是否兜底直连”配置的方法（配置可能在运行中被修改）
        /// </summary>
        private readonly Func<bool> fallbackDirectProvider;

        /// <summary>
        /// 读取“PAC 走不通时阻止连接”配置的方法（配置可能在运行中被修改）
        /// </summary>
        private readonly Func<bool> blockWhenPacFailsProvider;

        /// <summary>
        /// 阻止记录与提醒限频
        /// </summary>
        private readonly BlockMonitor blockMonitor;

        /// <summary>
        /// 上游代理冷却表：键为代理地址，值为冷却结束时间
        /// </summary>
        private readonly Dictionary<string, DateTime> upstreamCooldown = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 保护冷却表的锁
        /// </summary>
        private readonly object cooldownLock = new object();

        /// <summary>
        /// 监听器
        /// </summary>
        private TcpListener listener;

        /// <summary>
        /// 是否正在运行
        /// </summary>
        private volatile bool running;

        /// <summary>
        /// 构造本地代理
        /// </summary>
        public LocalProxyServer(IRouteResolver resolver, ProxyStats stats, BlockMonitor blockMonitor, Func<bool> fallbackDirectProvider, Func<bool> blockWhenPacFailsProvider)
        {
            this.resolver = resolver;
            this.stats = stats;
            this.blockMonitor = blockMonitor;
            this.fallbackDirectProvider = fallbackDirectProvider;
            this.blockWhenPacFailsProvider = blockWhenPacFailsProvider;
        }

        /// <summary>
        /// 是否正在运行
        /// </summary>
        public bool IsRunning
        {
            get { return running; }
        }

        /// <summary>
        /// 当前监听端口
        /// </summary>
        public int Port { get; private set; }

        /// <summary>
        /// 最近一次启动失败的原因
        /// </summary>
        public string LastStartError { get; private set; }

        /// <summary>
        /// 启动监听
        /// </summary>
        public bool Start(int port)
        {
            try
            {
                // 只监听本机地址
                listener = new TcpListener(IPAddress.Parse(AppConstants.ListenAddress), port);
                // 监听队列长度
                listener.Start(AppConstants.ListenBacklog);
                Port = port;
                LastStartError = null;
                running = true;
                Task acceptLoop = Task.Run(new Func<Task>(AcceptLoopAsync));
                TaskHelper.ObserveFault(acceptLoop);
                AppLogger.Info("本地代理已启动：" + AppConstants.ListenAddress + ":" + port);
                return true;
            }
            catch (Exception ex)
            {
                running = false;
                LastStartError = ex.Message;
                AppLogger.Error("本地代理启动失败，端口 " + port, ex);
                return false;
            }
        }

        /// <summary>
        /// 停止监听（已建立的连接会随进程退出而关闭）
        /// </summary>
        public void Stop()
        {
            running = false;
            try
            {
                if (listener != null)
                {
                    listener.Stop();
                }
                AppLogger.Info("本地代理已停止");
            }
            catch (Exception ex)
            {
                AppLogger.Error("停止本地代理失败", ex);
            }
        }

        /// <summary>
        /// 循环接受新连接
        /// </summary>
        private async Task AcceptLoopAsync()
        {
            while (running)
            {
                TcpClient client = null;
                bool acceptFailed = false;
                try
                {
                    client = await listener.AcceptTcpClientAsync();
                }
                catch (Exception ex)
                {
                    // 停止监听时也会抛出异常，此时不算错误
                    if (running)
                    {
                        AppLogger.Error("接受连接失败", ex);
                        acceptFailed = true;
                    }
                }
                if (acceptFailed)
                {
                    // 接受连接失败后的重试间隔
                    await Task.Delay(AppConstants.AcceptRetryDelayMs);
                    continue;
                }
                if (client != null)
                {
                    // 每个连接独立处理，不等待其结束
                    Task handler = HandleClientAsync(client);
                    TaskHelper.ObserveFault(handler);
                }
            }
        }

        /// <summary>
        /// 处理一个客户端连接
        /// </summary>
        private async Task HandleClientAsync(TcpClient client)
        {
            stats.ConnectionOpened();
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    NetworkStream clientStream = client.GetStream();
                    HttpHeadBlock head = await HttpHeadBlock.ReadAsync(clientStream);
                    if (head == null)
                    {
                        return;
                    }
                    string[] parts = head.FirstLine.Split(' ');
                    if (parts.Length < 3)
                    {
                        await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "无法识别的请求行：" + head.FirstLine);
                        return;
                    }
                    string method = parts[0];
                    string target = parts[1];
                    string version = parts[2];
                    if (string.Equals(method, MethodConnect, StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleConnectAsync(client, clientStream, head, target);
                    }
                    else if (target.StartsWith(HttpUrlPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleHttpAsync(client, clientStream, head, method, target, version);
                    }
                    else
                    {
                        await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "本程序只作为代理使用，不支持直接访问：" + head.FirstLine);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("处理连接时发生异常", ex);
            }
            finally
            {
                stats.ConnectionClosed();
            }
        }

        /// <summary>
        /// 处理 HTTPS 隧道请求（CONNECT host:port）
        /// </summary>
        private async Task HandleConnectAsync(TcpClient client, NetworkStream clientStream, HttpHeadBlock head, string target)
        {
            string host;
            int port;
            // CONNECT 目标未写端口时默认 443
            if (!HostPortParser.TryParse(target, AppConstants.DefaultHttpsPort, out host, out port))
            {
                await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "无法识别的目标地址：" + target);
                return;
            }
            string label = "CONNECT " + HostPortParser.Format(host, port);
            // 交给 PAC 判定时使用 https 地址，443 端口省略不写
            string pacUrl = port == AppConstants.DefaultHttpsPort
                ? "https://" + HostPortParser.FormatHostForUrl(host) + "/"
                : "https://" + HostPortParser.Format(host, port) + "/";
            ResolveResult decision = resolver.Resolve(pacUrl, host);
            // 每个请求只读取一次阻止开关，保证判定与连接两个阶段使用同一个值
            bool blockWhenPacFails = blockWhenPacFailsProvider();
            if (blockWhenPacFails && decision.PacUnavailable)
            {
                await BlockAsync(clientStream, label, host, decision.UnavailableReason);
                return;
            }
            Stopwatch watch = Stopwatch.StartNew();
            UpstreamConnection upstream = await ConnectWithFailoverAsync(decision, host, port, true, blockWhenPacFails);
            if (!upstream.Success)
            {
                await RespondConnectFailureAsync(clientStream, label, host, decision, upstream, blockWhenPacFails);
                return;
            }
            using (TcpClient upstreamClient = upstream.Client)
            {
                NetworkStream upstreamStream = upstreamClient.GetStream();
                byte[] established = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                await clientStream.WriteAsync(established, 0, established.Length);
                if (upstream.Leftover != null && upstream.Leftover.Length > 0)
                {
                    await clientStream.WriteAsync(upstream.Leftover, 0, upstream.Leftover.Length);
                }
                if (head.ExtraLength > 0)
                {
                    await upstreamStream.WriteAsync(head.Buffer, head.HeaderLength, head.ExtraLength);
                }
                LogSuccess(label, decision, upstream.Route, watch.ElapsedMilliseconds);
                await PipeAsync(client, upstreamClient);
            }
        }

        /// <summary>
        /// 处理普通 HTTP 请求（请求行为绝对地址）
        /// </summary>
        private async Task HandleHttpAsync(TcpClient client, NetworkStream clientStream, HttpHeadBlock head, string method, string target, string version)
        {
            Uri uri;
            if (!Uri.TryCreate(target, UriKind.Absolute, out uri))
            {
                await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "无法识别的地址：" + target);
                return;
            }
            string host = uri.DnsSafeHost;
            int port = uri.Port;
            string label = method + " " + uri.GetLeftPart(UriPartial.Authority);
            ResolveResult decision = resolver.Resolve(uri.AbsoluteUri, host);
            // 每个请求只读取一次阻止开关，保证判定与连接两个阶段使用同一个值
            bool blockWhenPacFails = blockWhenPacFailsProvider();
            if (blockWhenPacFails && decision.PacUnavailable)
            {
                await BlockAsync(clientStream, label, host, decision.UnavailableReason);
                return;
            }
            Stopwatch watch = Stopwatch.StartNew();
            UpstreamConnection upstream = await ConnectWithFailoverAsync(decision, host, port, false, blockWhenPacFails);
            if (!upstream.Success)
            {
                await RespondConnectFailureAsync(clientStream, label, host, decision, upstream, blockWhenPacFails);
                return;
            }
            using (TcpClient upstreamClient = upstream.Client)
            {
                NetworkStream upstreamStream = upstreamClient.GetStream();
                // 直连或经 SOCKS 代理时，连接的另一端就是目标服务器，请求行要改用相对路径
                bool originForm = upstream.Route.IsDirect || upstream.Route.IsSocks;
                byte[] forwardHead = BuildForwardHead(head, method, target, uri, version, originForm);
                await upstreamStream.WriteAsync(forwardHead, 0, forwardHead.Length);
                if (head.ExtraLength > 0)
                {
                    await upstreamStream.WriteAsync(head.Buffer, head.HeaderLength, head.ExtraLength);
                }
                LogSuccess(label, decision, upstream.Route, watch.ElapsedMilliseconds);
                await PipeAsync(client, upstreamClient);
            }
        }

        /// <summary>
        /// 生成转发给上游的请求头：直接发给目标服务器（直连或经 SOCKS 代理）时改为相对路径，并统一改为短连接
        /// </summary>
        private static byte[] BuildForwardHead(HttpHeadBlock head, string method, string target, Uri uri, string version, bool originForm)
        {
            StringBuilder builder = new StringBuilder();
            string requestTarget = target;
            if (originForm)
            {
                // 直接发给目标服务器时，请求行使用相对路径（直接截取原始地址，避免重新编码）
                int slash = target.IndexOf('/', HttpUrlPrefix.Length);
                requestTarget = slash >= 0 ? target.Substring(slash) : "/";
            }
            builder.Append(method).Append(' ').Append(requestTarget).Append(' ').Append(version).Append("\r\n");
            bool hasHost = false;
            for (int i = 1; i < head.Lines.Length; i++)
            {
                string line = head.Lines[i];
                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }
                string name = line.Substring(0, colon).Trim();
                if (IsHopByHopHeader(name))
                {
                    continue;
                }
                if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
                {
                    hasHost = true;
                }
                builder.Append(line).Append("\r\n");
            }
            if (!hasHost)
            {
                builder.Append("Host: ").Append(uri.Authority).Append("\r\n");
            }
            // 每个连接只转发一个请求，避免同一连接上出现发往不同主机的请求
            builder.Append("Connection: close\r\n\r\n");
            return HttpHeadBlock.HeaderEncoding.GetBytes(builder.ToString());
        }

        /// <summary>
        /// 判断是否为需要移除的逐跳请求头
        /// </summary>
        private static bool IsHopByHopHeader(string name)
        {
            foreach (string header in HopByHopHeaders)
            {
                if (string.Equals(header, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 按候选顺序连接上游，前一个失败就尝试下一个
        /// </summary>
        private async Task<UpstreamConnection> ConnectWithFailoverAsync(ResolveResult decision, string host, int port, bool tunnel, bool blockWhenPacFails)
        {
            UpstreamConnection result = new UpstreamConnection();
            // 开启“PAC 走不通时阻止连接”时不补兜底直连
            bool allowFallbackDirect = !blockWhenPacFails && fallbackDirectProvider();
            foreach (ProxyRoute route in BuildCandidates(decision.Routes, allowFallbackDirect))
            {
                TcpClient upstream = null;
                string error = null;
                try
                {
                    if (route.IsDirect)
                    {
                        upstream = await ConnectTcpAsync(host, port);
                    }
                    else
                    {
                        upstream = await ConnectTcpAsync(route.Host, route.Port);
                        if (route.IsSocks)
                        {
                            // SOCKS 代理：握手成功后连接直通目标服务器，HTTPS 隧道与普通 HTTP 请求都用这条连接
                            await Socks5Handshake.ConnectAsync(upstream.GetStream(), host, port);
                        }
                        else if (tunnel)
                        {
                            result.Leftover = await EstablishTunnelAsync(upstream.GetStream(), host, port);
                        }
                    }
                    result.Client = upstream;
                    result.Route = route;
                    if (!route.IsDirect)
                    {
                        ClearCooldown(route);
                        // 经 PAC 代理连接成功，说明网络已恢复
                        blockMonitor.RecordRecovered();
                    }
                    return result;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    AppLogger.Error("经 " + route + " 连接 " + HostPortParser.Format(host, port) + " 失败", ex);
                    if (upstream != null)
                    {
                        upstream.Close();
                    }
                }
                result.Errors.Add(route + " → " + error);
                if (!route.IsDirect)
                {
                    MarkCooldown(route);
                }
            }
            return result;
        }

        /// <summary>
        /// 生成候选路线：冷却中的上游代理排到后面；允许兜底直连时在末尾补上直连
        /// </summary>
        private List<ProxyRoute> BuildCandidates(List<ProxyRoute> routes, bool allowFallbackDirect)
        {
            List<ProxyRoute> ready = new List<ProxyRoute>();
            List<ProxyRoute> cooling = new List<ProxyRoute>();
            bool hasDirect = false;
            foreach (ProxyRoute route in routes)
            {
                if (route.IsDirect)
                {
                    hasDirect = true;
                    ready.Add(route);
                }
                else if (IsCoolingDown(route))
                {
                    cooling.Add(route);
                }
                else
                {
                    ready.Add(route);
                }
            }
            ready.AddRange(cooling);
            if (!hasDirect && allowFallbackDirect)
            {
                ready.Add(ProxyRoute.Direct());
            }
            return ready;
        }

        /// <summary>
        /// 判断上游代理是否处于冷却期
        /// </summary>
        private bool IsCoolingDown(ProxyRoute route)
        {
            lock (cooldownLock)
            {
                DateTime until;
                return upstreamCooldown.TryGetValue(route.Key, out until) && until > DateTime.Now;
            }
        }

        /// <summary>
        /// 标记上游代理进入冷却期
        /// </summary>
        private void MarkCooldown(ProxyRoute route)
        {
            lock (cooldownLock)
            {
                // 上游代理失败后的冷却时间
                upstreamCooldown[route.Key] = DateTime.Now.AddSeconds(AppConstants.UpstreamCooldownSeconds);
            }
        }

        /// <summary>
        /// 上游代理恢复正常后解除冷却
        /// </summary>
        private void ClearCooldown(ProxyRoute route)
        {
            lock (cooldownLock)
            {
                upstreamCooldown.Remove(route.Key);
            }
        }

        /// <summary>
        /// 建立 TCP 连接：IPv4 优先，带超时
        /// </summary>
        private static async Task<TcpClient> ConnectTcpAsync(string host, int port)
        {
            IPAddress[] addresses = await ResolveAddressesAsync(host);
            Exception lastError = null;
            int attempts = 0;
            foreach (IPAddress address in addresses)
            {
                // 单个主机最多尝试的地址个数
                if (attempts >= AppConstants.MaxAddressesPerHost)
                {
                    break;
                }
                attempts++;
                TcpClient client = new TcpClient(address.AddressFamily);
                Task connectTask = client.ConnectAsync(address, port);
                // 连接超时时间
                Task finished = await Task.WhenAny(connectTask, Task.Delay(AppConstants.ConnectTimeoutMs));
                if (finished == connectTask && connectTask.Status == TaskStatus.RanToCompletion)
                {
                    client.NoDelay = true;
                    return client;
                }
                client.Close();
                TaskHelper.ObserveFault(connectTask);
                if (finished == connectTask && connectTask.Exception != null)
                {
                    lastError = connectTask.Exception.GetBaseException();
                }
                else
                {
                    lastError = new TimeoutException("连接超时：" + HostPortParser.Format(address.ToString(), port));
                }
            }
            if (lastError != null)
            {
                throw lastError;
            }
            throw new IOException("没有可用的地址：" + host);
        }

        /// <summary>
        /// 解析主机地址，IPv4 排在 IPv6 前面
        /// </summary>
        private static async Task<IPAddress[]> ResolveAddressesAsync(string host)
        {
            IPAddress literal;
            if (IPAddress.TryParse(host, out literal))
            {
                return new IPAddress[] { literal };
            }
            IPAddress[] all = await Dns.GetHostAddressesAsync(host);
            List<IPAddress> ordered = new List<IPAddress>();
            foreach (IPAddress address in all)
            {
                if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    ordered.Add(address);
                }
            }
            foreach (IPAddress address in all)
            {
                if (address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    ordered.Add(address);
                }
            }
            return ordered.ToArray();
        }

        /// <summary>
        /// 通过上游代理建立隧道；返回上游在响应头之后多发的字节
        /// </summary>
        private static async Task<byte[]> EstablishTunnelAsync(NetworkStream stream, string host, int port)
        {
            string authority = HostPortParser.Format(host, port);
            string request = "CONNECT " + authority + " HTTP/1.1\r\n"
                + "Host: " + authority + "\r\n"
                + "Proxy-Connection: Keep-Alive\r\n"
                + "User-Agent: " + AppConstants.UserAgent + "\r\n\r\n";
            byte[] bytes = Encoding.ASCII.GetBytes(request);
            await stream.WriteAsync(bytes, 0, bytes.Length);
            Task<HttpHeadBlock> readTask = HttpHeadBlock.ReadAsync(stream);
            // 等待上游代理响应的超时时间
            Task finished = await Task.WhenAny(readTask, Task.Delay(AppConstants.ConnectTimeoutMs));
            if (finished != readTask)
            {
                TaskHelper.ObserveFault(readTask);
                throw new TimeoutException("上游代理响应超时");
            }
            HttpHeadBlock response = await readTask;
            if (response == null)
            {
                throw new IOException("上游代理关闭了连接");
            }
            // 只有 200 表示隧道建立成功
            if (ParseStatusCode(response.FirstLine) != StatusOk)
            {
                throw new IOException("上游代理拒绝：" + response.FirstLine);
            }
            if (response.ExtraLength <= 0)
            {
                return null;
            }
            byte[] leftover = new byte[response.ExtraLength];
            Buffer.BlockCopy(response.Buffer, response.HeaderLength, leftover, 0, response.ExtraLength);
            return leftover;
        }

        /// <summary>
        /// 从状态行解析状态码，例如“HTTP/1.1 200 Connection established”
        /// </summary>
        private static int ParseStatusCode(string statusLine)
        {
            string[] parts = statusLine.Split(' ');
            int code;
            if (parts.Length >= 2 && int.TryParse(parts[1], out code))
            {
                return code;
            }
            return -1;
        }

        /// <summary>
        /// 双向转发数据，直到任一方向结束
        /// </summary>
        private static async Task PipeAsync(TcpClient clientSide, TcpClient upstreamSide)
        {
            NetworkStream clientStream = clientSide.GetStream();
            NetworkStream upstreamStream = upstreamSide.GetStream();
            // 双向转发时的缓冲区大小
            Task upload = clientStream.CopyToAsync(upstreamStream, AppConstants.CopyBufferSize);
            Task download = upstreamStream.CopyToAsync(clientStream, AppConstants.CopyBufferSize);
            TaskHelper.ObserveFault(upload);
            TaskHelper.ObserveFault(download);
            Task first = await Task.WhenAny(upload, download);
            if (first.Status != TaskStatus.RanToCompletion)
            {
                // 一方异常断开，直接结束，两个连接都会被关闭
                return;
            }
            // 一个方向正常结束后，告诉对端不会再发送数据，并给另一个方向留出收尾时间
            TcpClient finishedTarget = first == upload ? upstreamSide : clientSide;
            if (finishedTarget.Client != null && finishedTarget.Client.Connected)
            {
                finishedTarget.Client.Shutdown(SocketShutdown.Send);
            }
            Task other = first == upload ? download : upload;
            // 等待另一个方向收尾的最长时间
            await Task.WhenAny(other, Task.Delay(AppConstants.PipeDrainTimeoutMs));
        }

        /// <summary>
        /// 向客户端返回错误响应
        /// </summary>
        private static async Task WriteErrorResponseAsync(NetworkStream stream, int statusCode, string reason, string message)
        {
            byte[] body = Encoding.UTF8.GetBytes(message + "\n");
            string head = "HTTP/1.1 " + statusCode + " " + reason + "\r\n"
                + "Content-Type: text/plain; charset=utf-8\r\n"
                + "Content-Length: " + body.Length + "\r\n"
                + "Connection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            await stream.WriteAsync(headBytes, 0, headBytes.Length);
            await stream.WriteAsync(body, 0, body.Length);
        }

        /// <summary>
        /// 记录成功建立的连接
        /// </summary>
        private static void LogSuccess(string label, ResolveResult decision, ProxyRoute route, long elapsedMs)
        {
            AppLogger.Info(label + " | 判定：" + decision.Describe() + " | 实际：" + route + " | 建立耗时 " + elapsedMs + "ms");
        }

        /// <summary>
        /// 全部候选路线都失败后的响应：开启阻止且 PAC 没有给出直连时按“阻止”处理（不直连），否则按普通失败返回 502
        /// </summary>
        private async Task RespondConnectFailureAsync(NetworkStream clientStream, string label, string host, ResolveResult decision, UpstreamConnection upstream, bool blockWhenPacFails)
        {
            string errors = string.Join("；", upstream.Errors);
            if (blockWhenPacFails && !decision.HasDirectRoute())
            {
                await BlockAsync(clientStream, label, host, "PAC 给出的代理都连不上（" + errors + "）");
                return;
            }
            ReportFailure(label, decision, upstream);
            await WriteErrorResponseAsync(clientStream, 502, "Bad Gateway", "Claude PAC 代理无法连接目标：" + errors);
        }

        /// <summary>
        /// 按“PAC 走不通时阻止连接”拒绝请求：记录日志与阻止次数，向 Claude 返回 503 和原因
        /// </summary>
        private async Task BlockAsync(NetworkStream clientStream, string label, string host, string reason)
        {
            blockMonitor.RecordBlocked(host, reason);
            AppLogger.Warn(label + " | 已阻止（PAC 走不通时不直连）：" + reason);
            // 阻止连接时返回的状态码与状态说明
            await WriteErrorResponseAsync(clientStream, AppConstants.BlockedStatusCode, AppConstants.BlockedStatusReason,
                "Claude PAC 代理：" + reason + "，已按设置阻止直连（托盘菜单“Claude 的 PAC 规则”→“PAC 走不通时阻止连接（不直连）”）。");
        }

        /// <summary>
        /// 记录并统计全部候选路线都失败的连接
        /// </summary>
        private void ReportFailure(string label, ResolveResult decision, UpstreamConnection upstream)
        {
            stats.RecordFailure(label);
            AppLogger.Warn(label + " | 判定：" + decision.Describe() + " | 全部失败：" + string.Join("；", upstream.Errors));
        }
    }
}
