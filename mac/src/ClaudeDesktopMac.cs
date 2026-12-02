using System.Collections.Generic;
using System.Diagnostics;

namespace ClaudePacProxy
{
    /// <summary>
    /// 控制 macOS 上的 Claude 桌面版：判断是否运行、退出后重新打开（托管策略的改动需要重启桌面版才生效）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class ClaudeDesktopMac
    {
        /// <summary>
        /// pgrep 命令路径
        /// </summary>
        private const string Pgrep = "/usr/bin/pgrep";

        /// <summary>
        /// Claude 桌面版是否正在运行
        /// </summary>
        public static bool IsRunning()
        {
            // Claude 桌面版的应用名称
            return ProcessRunner.Run(Pgrep, new List<string> { "-x", MacConstants.ClaudeDesktopAppName }, out _) == 0;
        }

        /// <summary>
        /// 重启 Claude 桌面版：请求退出，等待进程结束后重新打开；没有运行时直接打开
        /// </summary>
        public static bool Restart(out string message)
        {
            if (IsRunning())
            {
                ProcessRunner.Run("/usr/bin/osascript", new List<string> { "-e", "tell application \"" + MacConstants.ClaudeDesktopAppName + "\" to quit" }, out _);
                Stopwatch watch = Stopwatch.StartNew();
                // 等待 Claude 桌面版退出的最长时间
                while (IsRunning() && watch.ElapsedMilliseconds < MacConstants.ClaudeQuitWaitMs)
                {
                    System.Threading.Thread.Sleep(300);
                }
                if (IsRunning())
                {
                    message = "Claude 桌面版没有在 " + MacConstants.ClaudeQuitWaitMs / 1000 + " 秒内退出，请手动退出后再打开";
                    return false;
                }
            }
            int code = ProcessRunner.Run("/usr/bin/open", new List<string> { "-a", MacConstants.ClaudeDesktopAppName }, out string output);
            message = code == 0 ? "已重新打开 Claude 桌面版" : "打开 Claude 桌面版失败：" + output;
            return code == 0;
        }
    }
}
