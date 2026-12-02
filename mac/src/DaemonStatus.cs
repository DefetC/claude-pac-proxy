using System;
using System.IO;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// 后台服务的运行状态：后台服务每隔几秒写入数据目录的 status.json，命令行读取后显示（相当于 Windows 版托盘菜单的状态行）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public class DaemonStatus
    {
        /// <summary>
        /// 后台服务进程号
        /// </summary>
        public int Pid { get; set; }

        /// <summary>
        /// 监听端口
        /// </summary>
        public int Port { get; set; }

        /// <summary>
        /// 启动时间
        /// </summary>
        public DateTime StartedAt { get; set; }

        /// <summary>
        /// 状态更新时间
        /// </summary>
        public DateTime UpdatedAt { get; set; }

        /// <summary>
        /// 累计连接数
        /// </summary>
        public long TotalConnections { get; set; }

        /// <summary>
        /// 累计失败数
        /// </summary>
        public long FailedConnections { get; set; }

        /// <summary>
        /// 累计阻止数
        /// </summary>
        public long BlockedConnections { get; set; }

        /// <summary>
        /// 最近 1 分钟内是否有连接被阻止
        /// </summary>
        public bool BlockingRecently { get; set; }

        /// <summary>
        /// 最近 1 分钟内是否有上游连接失败
        /// </summary>
        public bool FailingRecently { get; set; }

        /// <summary>
        /// 最近 1 分钟内 PAC 是否不可用（在线地址与本地缓存都不能用）
        /// </summary>
        public bool PacRecentlyFailed { get; set; }

        /// <summary>
        /// 最近 1 分钟内是否改用过本地缓存
        /// </summary>
        public bool PacCacheRecentlyUsed { get; set; }

        /// <summary>
        /// 最近一次 PAC 错误
        /// </summary>
        public string LastPacError { get; set; }

        /// <summary>
        /// 写入状态文件（先写临时文件再替换）；失败只记日志
        /// </summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppConstants.DataDirectory);
                string path = MacConstants.StatusFilePath;
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonFormatter.Indent(JsonCodec.Serialize(this)), new UTF8Encoding(false));
                File.Move(temp, path, true);
            }
            catch (Exception ex)
            {
                AppLogger.Error("写入状态文件失败", ex);
            }
        }

        /// <summary>
        /// 读取正在运行的后台服务的状态：文件不存在、过期或进程已不存在时返回 null
        /// </summary>
        public static DaemonStatus LoadRunning()
        {
            string path = MacConstants.StatusFilePath;
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                DaemonStatus status = JsonCodec.Deserialize<DaemonStatus>(File.ReadAllText(path, Encoding.UTF8));
                // 状态文件超过规定时间未更新即认为已停止
                if (status == null || status.UpdatedAt < DateTime.Now.AddSeconds(-MacConstants.StatusStaleSeconds))
                {
                    return null;
                }
                return IsProcessAlive(status.Pid) ? status : null;
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取状态文件失败", ex);
                return null;
            }
        }

        /// <summary>
        /// 删除状态文件（后台服务退出时调用）
        /// </summary>
        public static void Delete()
        {
            try
            {
                if (File.Exists(MacConstants.StatusFilePath))
                {
                    File.Delete(MacConstants.StatusFilePath);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("删除状态文件失败", ex);
            }
        }

        /// <summary>
        /// 进程是否还在运行
        /// </summary>
        private static bool IsProcessAlive(int pid)
        {
            if (pid <= 0)
            {
                return false;
            }
            // ps -p 在进程存在时退出码为 0
            return ProcessRunner.Run("/bin/ps", new[] { "-p", pid.ToString() }, out _) == 0;
        }
    }
}
