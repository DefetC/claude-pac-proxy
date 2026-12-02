using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 只监听本机的极简 HTTP 服务，把包装后的 PAC 脚本（在线下载的与本地缓存的）提供给 WinHTTP 执行。
    /// WinHTTP 不支持 file:// 形式的 PAC 地址，也不能直接接收脚本内容，但可以执行 http://127.0.0.1 上的 PAC，因此需要这个服务。
    /// 端口由系统随机分配，首次需要时才启动。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/26
    /// </remarks>
    public class PacCacheServer : IDisposable
    {
        /// <summary>
        /// 请求头结束标记（空行）
        /// </summary>
        private const string HeaderEndMarker = "\r\n\r\n";

        /// <summary>
        /// 找不到缓存文件时返回的内容
        /// </summary>
        private const string NotFoundBody = "not found";

        /// <summary>
        /// 保护启动与停止状态的锁
        /// </summary>
        private readonly object stateLock = new object();

        /// <summary>
        /// 按文件名读取缓存内容；返回 null 表示没有这个文件
        /// </summary>
        private readonly Func<string, byte[]> contentProvider;

        /// <summary>
        /// 监听器（未启动时为 null）
        /// </summary>
        private TcpListener listener;

        /// <summary>
        /// 系统分配的监听端口
        /// </summary>
        private int port;

        /// <summary>
        /// 是否已停止（停止后不再启动）
        /// </summary>
        private volatile bool stopped;

        /// <summary>
        /// 构造缓存服务
        /// </summary>
        /// <param name="contentProvider">按文件名读取缓存内容的方法</param>
        public PacCacheServer(Func<string, byte[]> contentProvider)
        {
            this.contentProvider = contentProvider;
        }

        /// <summary>
        /// 确保服务已启动；启动失败时返回 false
        /// </summary>
        public bool EnsureStarted()
        {
            lock (stateLock)
            {
                if (listener != null)
                {
                    return true;
                }
                if (stopped)
                {
                    return false;
                }
                try
                {
                    // 只监听本机，端口 0 表示由系统分配空闲端口
                    TcpListener created = new TcpListener(IPAddress.Loopback, 0);
                    created.Start();
                    port = ((IPEndPoint)created.LocalEndpoint).Port;
                    listener = created;
                    Thread acceptThread = new Thread(AcceptLoop);
                    acceptThread.IsBackground = true;
                    acceptThread.Name = "PacCacheServer";
                    acceptThread.Start(created);
                    // 本地代理监听地址（同为本机回环地址）
                    AppLogger.Info("PAC 本地缓存服务已启动：http://" + AppConstants.ListenAddress + ":" + port + "/");
                    return true;
                }
                catch (Exception ex)
                {
                    AppLogger.Error("启动 PAC 本地缓存服务失败", ex);
                    return false;
                }
            }
        }

        /// <summary>
        /// 生成缓存文件的访问地址；带上版本号，缓存内容更新后 WinHTTP 会当作新脚本重新下载
        /// </summary>
        public string BuildUrl(string fileName, long version)
        {
            // 本地代理监听地址（同为本机回环地址）
            return "http://" + AppConstants.ListenAddress + ":" + port + "/" + fileName + "?v=" + version;
        }

        /// <summary>
        /// 停止服务
        /// </summary>
        public void Dispose()
        {
            lock (stateLock)
            {
                stopped = true;
                if (listener == null)
                {
                    return;
                }
                try
                {
                    listener.Stop();
                }
                catch (Exception ex)
                {
                    AppLogger.Error("停止 PAC 本地缓存服务失败", ex);
                }
                listener = null;
            }
        }

        /// <summary>
        /// 后台线程：循环接受连接，逐个处理（请求很少且很小，无需并发）
        /// </summary>
        private void AcceptLoop(object state)
        {
            TcpListener current = (TcpListener)state;
            while (!stopped)
            {
                TcpClient client;
                try
                {
                    client = current.AcceptTcpClient();
                }
                catch (Exception ex)
                {
                    // 停止监听时也会抛出异常，此时不算错误
                    if (!stopped)
                    {
                        AppLogger.Error("PAC 本地缓存服务接受连接失败", ex);
                        // 接受连接失败后的重试间隔
                        Thread.Sleep(AppConstants.AcceptRetryDelayMs);
                    }
                    continue;
                }
                try
                {
                    HandleClient(client);
                }
                catch (Exception ex)
                {
                    AppLogger.Error("PAC 本地缓存服务处理请求失败", ex);
                }
                finally
                {
                    client.Close();
                }
            }
        }

        /// <summary>
        /// 处理一个请求：返回请求的缓存文件，找不到时返回 404
        /// </summary>
        private void HandleClient(TcpClient client)
        {
            // PAC 下载超时时间（同样用作本地读写超时）
            client.ReceiveTimeout = AppConstants.PacDownloadTimeoutMs;
            client.SendTimeout = AppConstants.PacDownloadTimeoutMs;
            NetworkStream stream = client.GetStream();
            string fileName = ReadRequestedFileName(stream);
            byte[] content = string.IsNullOrEmpty(fileName) ? null : contentProvider(fileName);
            if (content == null)
            {
                WriteResponse(stream, "404 Not Found", "text/plain", Encoding.ASCII.GetBytes(NotFoundBody));
                return;
            }
            // PAC 文件的 MIME 类型
            WriteResponse(stream, "200 OK", AppConstants.PacContentType, content);
        }

        /// <summary>
        /// 读取请求头，取出 GET 请求的文件名（去掉开头的斜杠和问号后的参数）；不是 GET 请求时返回 null
        /// </summary>
        private static string ReadRequestedFileName(NetworkStream stream)
        {
            // 读取请求头时的缓冲区大小
            byte[] buffer = new byte[AppConstants.InitialHeaderBufferSize];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = stream.Read(buffer, total, buffer.Length - total);
                if (read <= 0)
                {
                    break;
                }
                total += read;
                if (Encoding.ASCII.GetString(buffer, 0, total).Contains(HeaderEndMarker))
                {
                    break;
                }
            }
            string head = Encoding.ASCII.GetString(buffer, 0, total);
            int lineEnd = head.IndexOf("\r\n", StringComparison.Ordinal);
            string requestLine = lineEnd >= 0 ? head.Substring(0, lineEnd) : head;
            // 请求行格式：GET /文件名?v=版本 HTTP/1.1
            string[] parts = requestLine.Split(' ');
            if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            string path = parts[1];
            int queryStart = path.IndexOf('?');
            if (queryStart >= 0)
            {
                path = path.Substring(0, queryStart);
            }
            return path.TrimStart('/');
        }

        /// <summary>
        /// 写出完整的 HTTP 响应（写完即关闭连接）
        /// </summary>
        private static void WriteResponse(NetworkStream stream, string status, string contentType, byte[] body)
        {
            string header = "HTTP/1.1 " + status + "\r\n"
                + "Content-Type: " + contentType + "\r\n"
                + "Content-Length: " + body.Length + "\r\n"
                + "Cache-Control: no-cache\r\n"
                + "Connection: close\r\n"
                + "\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }
    }
}
