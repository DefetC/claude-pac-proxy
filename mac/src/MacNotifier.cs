using System.Collections.Generic;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// 用 osascript 显示 macOS 系统通知（无需图形界面程序）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class MacNotifier
    {
        /// <summary>
        /// osascript 命令路径
        /// </summary>
        private const string Osascript = "/usr/bin/osascript";

        /// <summary>
        /// 显示一条通知；失败只记日志
        /// </summary>
        public static void Show(string title, string text)
        {
            string script = "display notification " + Quote(text) + " with title " + Quote(AppConstants.AppDisplayName) + " subtitle " + Quote(title);
            int code = ProcessRunner.Run(Osascript, new List<string> { "-e", script }, out string output);
            if (code != 0)
            {
                AppLogger.Warn("显示系统通知失败（" + code + "）：" + output);
            }
        }

        /// <summary>
        /// 生成 AppleScript 字符串字面量：去掉控制字符（换行改为空格），转义反斜杠与双引号
        /// </summary>
        private static string Quote(string value)
        {
            StringBuilder builder = new StringBuilder();
            foreach (char c in value ?? string.Empty)
            {
                if (c == '\r' || c == '\n' || c == '\t')
                {
                    builder.Append(' ');
                }
                else if (!char.IsControl(c))
                {
                    builder.Append(c);
                }
            }
            return "\"" + builder.ToString().Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
