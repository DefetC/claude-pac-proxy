using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ClaudePacProxy
{
    /// <summary>
    /// 运行外部命令（launchctl、osascript、pgrep、open、sudo 等）的工具
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class ProcessRunner
    {
        /// <summary>
        /// 外部命令的默认超时时间（毫秒）
        /// </summary>
        private const int DefaultTimeoutMs = 15000;

        /// <summary>
        /// 运行命令并捕获输出；返回退出码（超时或无法启动时返回 -1）
        /// </summary>
        public static int Run(string fileName, IEnumerable<string> arguments, out string output)
        {
            ProcessStartInfo info = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            try
            {
                using (Process process = Process.Start(info))
                {
                    // 同时读取两路输出，避免缓冲区写满导致子进程卡住
                    var stdoutTask = process.StandardOutput.ReadToEndAsync();
                    var stderrTask = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(DefaultTimeoutMs))
                    {
                        TryKill(process);
                        output = "命令超时：" + fileName;
                        return -1;
                    }
                    output = (stdoutTask.Result + stderrTask.Result).Trim();
                    return process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("运行命令失败：" + fileName, ex);
                output = ex.Message;
                return -1;
            }
        }

        /// <summary>
        /// 运行命令并让它直接使用当前终端（用于 sudo 输入密码）；返回退出码，无法启动时返回 -1
        /// </summary>
        public static int RunInteractive(string fileName, IEnumerable<string> arguments)
        {
            ProcessStartInfo info = new ProcessStartInfo(fileName) { UseShellExecute = false };
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            try
            {
                using (Process process = Process.Start(info))
                {
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("运行命令失败：" + fileName, ex);
                return -1;
            }
        }

        /// <summary>
        /// 尝试结束进程，失败只记日志
        /// </summary>
        private static void TryKill(Process process)
        {
            try
            {
                process.Kill(true);
            }
            catch (Exception ex)
            {
                AppLogger.Error("结束超时的命令失败", ex);
            }
        }
    }
}
