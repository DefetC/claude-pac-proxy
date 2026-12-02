using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// 简单的文件日志：按天生成文件，自动清理过期日志，线程安全
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class AppLogger
    {
        /// <summary>
        /// 写日志时使用的锁对象
        /// </summary>
        private static readonly object WriteLock = new object();

        /// <summary>
        /// 日志文件编码（UTF-8 不带 BOM）
        /// </summary>
        private static readonly Encoding LogEncoding = new UTF8Encoding(false);

        /// <summary>
        /// 是否写日志文件（以管理员身份执行一次性操作时关闭，避免在用户目录下留下属主为 root 的日志文件）
        /// </summary>
        private static volatile bool fileLoggingEnabled = true;

        /// <summary>
        /// 是否写日志文件
        /// </summary>
        public static bool FileLoggingEnabled
        {
            get { return fileLoggingEnabled; }
            set { fileLoggingEnabled = value; }
        }

        /// <summary>
        /// 上次清理过期日志的日期
        /// </summary>
        private static DateTime lastCleanupDate = DateTime.MinValue;

        /// <summary>
        /// 记录普通信息
        /// </summary>
        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        /// <summary>
        /// 记录警告信息
        /// </summary>
        public static void Warn(string message)
        {
            Write("WARN", message, null);
        }

        /// <summary>
        /// 记录错误信息及异常
        /// </summary>
        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message, ex);
        }

        /// <summary>
        /// 获取今天的日志文件路径
        /// </summary>
        public static string TodayLogFilePath()
        {
            // 日志文件名格式：proxy-yyyyMMdd.log
            return Path.Combine(AppConstants.LogDirectory, AppConstants.LogFilePrefix + DateTime.Now.ToString("yyyyMMdd") + ".log");
        }

        /// <summary>
        /// 写入一行日志
        /// </summary>
        private static void Write(string level, string message, Exception ex)
        {
            if (!fileLoggingEnabled)
            {
                return;
            }
            try
            {
                DateTime now = DateTime.Now;
                StringBuilder line = new StringBuilder();
                line.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level).Append("] ").Append(message);
                if (ex != null)
                {
                    line.Append(Environment.NewLine).Append(ex);
                }
                line.Append(Environment.NewLine);
                lock (WriteLock)
                {
                    Directory.CreateDirectory(AppConstants.LogDirectory);
                    File.AppendAllText(TodayLogFilePath(), line.ToString(), LogEncoding);
                    CleanupIfNeeded(now);
                }
            }
            catch (Exception writeEx)
            {
                // 日志本身写失败时只能输出到调试器，避免影响主流程
                Debug.WriteLine("写日志失败：" + writeEx);
            }
        }

        /// <summary>
        /// 每天清理一次超过保留天数的日志文件（调用方已持有写锁）
        /// </summary>
        private static void CleanupIfNeeded(DateTime now)
        {
            if (lastCleanupDate == now.Date)
            {
                return;
            }
            lastCleanupDate = now.Date;
            // 日志保留天数
            DateTime threshold = now.Date.AddDays(-AppConstants.LogRetentionDays);
            foreach (string file in Directory.GetFiles(AppConstants.LogDirectory, AppConstants.LogFilePrefix + "*.log"))
            {
                if (File.GetLastWriteTime(file) < threshold)
                {
                    File.Delete(file);
                }
            }
        }
    }
}
