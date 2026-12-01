using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 启动、重启 Claude 桌面应用
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class ClaudeAppController
    {
        /// <summary>
        /// 读取进程路径时的缓冲区长度
        /// </summary>
        private const int PathBufferLength = 1024;

        /// <summary>
        /// 轮询进程状态的间隔（毫秒）
        /// </summary>
        private const int PollIntervalMs = 300;

        /// <summary>
        /// Claude 桌面应用是否正在运行
        /// </summary>
        public static bool IsRunning()
        {
            // Claude 桌面应用路径特征
            return CountProcesses(AppConstants.ClaudeDesktopPathMarker) > 0;
        }

        /// <summary>
        /// 启动 Claude（与从开始菜单启动等效）
        /// </summary>
        public static void Start(string appId)
        {
            AppLogger.Info("启动 Claude：" + appId);
            Process.Start("explorer.exe", "shell:AppsFolder\\" + appId);
        }

        /// <summary>
        /// 重启 Claude：先正常关闭，关不掉再强制结束，然后重新启动。成功返回空，失败返回原因。
        /// 会阻塞调用线程，请在后台线程调用。
        /// </summary>
        public static string Restart(string appId)
        {
            AppLogger.Info("开始重启 Claude");
            // 先请求正常关闭窗口
            foreach (Process process in FindProcesses(AppConstants.ClaudeDesktopPathMarker))
            {
                using (process)
                {
                    CloseWindowQuietly(process);
                }
            }
            // 正常关闭的等待时间
            bool exited = WaitUntilExited(AppConstants.ClaudeCloseWaitMs);
            if (!exited)
            {
                AppLogger.Info("Claude 未在限定时间内退出，强制结束相关进程");
                // 强制结束桌面应用进程，以及它启动的会话进程
                KillProcesses(AppConstants.ClaudeDesktopPathMarker);
                KillProcesses(AppConstants.ClaudeSessionPathMarker);
                // 强制结束后的等待时间
                exited = WaitUntilExited(AppConstants.ClaudeKillWaitMs);
            }
            if (!exited)
            {
                return "无法关闭 Claude，请手动退出后再启动。";
            }
            // 进程全部退出后稍等片刻再启动
            Thread.Sleep(AppConstants.ClaudeRestartDelayMs);
            Start(appId);
            return null;
        }

        /// <summary>
        /// 请求进程正常关闭主窗口
        /// </summary>
        private static void CloseWindowQuietly(Process process)
        {
            try
            {
                if (process.MainWindowHandle != IntPtr.Zero)
                {
                    process.CloseMainWindow();
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("请求关闭 Claude 窗口失败，进程 " + process.Id, ex);
            }
        }

        /// <summary>
        /// 强制结束路径包含指定特征的 Claude 进程
        /// </summary>
        private static void KillProcesses(string pathMarker)
        {
            foreach (Process process in FindProcesses(pathMarker))
            {
                using (process)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error("强制结束进程失败，进程 " + process.Id, ex);
                    }
                }
            }
        }

        /// <summary>
        /// 等待 Claude 桌面应用全部退出
        /// </summary>
        private static bool WaitUntilExited(int timeoutMs)
        {
            DateTime deadline = DateTime.Now.AddMilliseconds(timeoutMs);
            while (DateTime.Now < deadline)
            {
                // Claude 桌面应用路径特征
                if (CountProcesses(AppConstants.ClaudeDesktopPathMarker) == 0)
                {
                    return true;
                }
                Thread.Sleep(PollIntervalMs);
            }
            return CountProcesses(AppConstants.ClaudeDesktopPathMarker) == 0;
        }

        /// <summary>
        /// 统计路径包含指定特征的 Claude 进程数
        /// </summary>
        private static int CountProcesses(string pathMarker)
        {
            List<Process> processes = FindProcesses(pathMarker);
            foreach (Process process in processes)
            {
                process.Dispose();
            }
            return processes.Count;
        }

        /// <summary>
        /// 查找路径包含指定特征的 Claude 进程（调用方负责释放）
        /// </summary>
        private static List<Process> FindProcesses(string pathMarker)
        {
            List<Process> result = new List<Process>();
            // Claude 相关进程的进程名
            foreach (Process process in Process.GetProcessesByName(AppConstants.ClaudeProcessName))
            {
                string path = GetProcessPath(process.Id);
                if (path != null && path.IndexOf(pathMarker, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result.Add(process);
                }
                else
                {
                    process.Dispose();
                }
            }
            return result;
        }

        /// <summary>
        /// 读取进程的可执行文件路径；无法读取时返回空
        /// </summary>
        private static string GetProcessPath(int processId)
        {
            // 只需要查询有限信息的权限
            IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (handle == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                StringBuilder builder = new StringBuilder(PathBufferLength);
                int size = builder.Capacity;
                if (NativeMethods.QueryFullProcessImageName(handle, 0, builder, ref size))
                {
                    return builder.ToString();
                }
                return null;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }
    }
}
