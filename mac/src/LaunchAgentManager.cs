using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudePacProxy
{
    /// <summary>
    /// 用 launchd（~/Library/LaunchAgents）管理后台服务：启动、停止、开机自启。
    /// 服务配置为“意外退出时自动重启”；开机自启对应配置中的 RunAtLoad。
    /// 后台服务由 launchd 启动，不继承终端里的环境变量，所以不会受 HTTPS_PROXY 等变量影响。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class LaunchAgentManager
    {
        /// <summary>
        /// launchctl 命令路径
        /// </summary>
        private const string Launchctl = "/bin/launchctl";

        /// <summary>
        /// 读取 plist 中 RunAtLoad 取值的正则
        /// </summary>
        private static readonly Regex RunAtLoadPattern = new Regex("<key>RunAtLoad</key>\\s*<(true|false)\\s*/>", RegexOptions.Compiled);

        /// <summary>
        /// 当前用户的 launchd 图形会话域，例如 gui/501
        /// </summary>
        private static string Domain
        {
            get { return "gui/" + GetUserId(); }
        }

        /// <summary>
        /// 服务在 launchd 中的完整名称，例如 gui/501/io.github.defetc.claude-pac-proxy
        /// </summary>
        private static string ServiceTarget
        {
            get { return Domain + "/" + MacConstants.LaunchAgentLabel; }
        }

        /// <summary>
        /// 是否已开启开机自启（以 plist 中的 RunAtLoad 为准）
        /// </summary>
        public static bool IsAutoStartEnabled()
        {
            string path = MacConstants.LaunchAgentPlistPath;
            if (!File.Exists(path))
            {
                return false;
            }
            Match match = RunAtLoadPattern.Match(File.ReadAllText(path));
            return match.Success && match.Groups[1].Value == "true";
        }

        /// <summary>
        /// 服务是否已加载到 launchd
        /// </summary>
        public static bool IsLoaded()
        {
            return ProcessRunner.Run(Launchctl, new[] { "print", ServiceTarget }, out _) == 0;
        }

        /// <summary>
        /// 启动后台服务：写入（或刷新）plist，重新加载并立即运行
        /// </summary>
        public static bool Start(out string message)
        {
            WritePlist(IsAutoStartEnabled());
            if (IsLoaded())
            {
                ProcessRunner.Run(Launchctl, new[] { "bootout", ServiceTarget }, out _);
            }
            int code = ProcessRunner.Run(Launchctl, new[] { "bootstrap", Domain, MacConstants.LaunchAgentPlistPath }, out string output);
            if (code != 0)
            {
                message = "launchctl bootstrap 失败（" + code + "）：" + output;
                return false;
            }
            ProcessRunner.Run(Launchctl, new[] { "kickstart", ServiceTarget }, out _);
            message = "已启动后台服务";
            return true;
        }

        /// <summary>
        /// 停止后台服务（从 launchd 卸载；开启了开机自启时，下次登录仍会自动启动）
        /// </summary>
        public static bool Stop(out string message)
        {
            if (!IsLoaded())
            {
                message = "后台服务没有在 launchd 中运行";
                return true;
            }
            int code = ProcessRunner.Run(Launchctl, new[] { "bootout", ServiceTarget }, out string output);
            message = code == 0 ? "已停止后台服务" : "launchctl bootout 失败（" + code + "）：" + output;
            return code == 0;
        }

        /// <summary>
        /// 开启或关闭开机自启：只改写 plist 的 RunAtLoad，不影响正在运行的服务
        /// </summary>
        public static void SetAutoStart(bool enabled)
        {
            WritePlist(enabled);
            AppLogger.Info("开机自启：" + (enabled ? "开启" : "关闭"));
        }

        /// <summary>
        /// 卸载服务并删除 plist（用于恢复默认）
        /// </summary>
        public static void Remove()
        {
            if (IsLoaded())
            {
                ProcessRunner.Run(Launchctl, new[] { "bootout", ServiceTarget }, out _);
            }
            if (File.Exists(MacConstants.LaunchAgentPlistPath))
            {
                File.Delete(MacConstants.LaunchAgentPlistPath);
            }
        }

        /// <summary>
        /// 生成并写入 plist：运行当前可执行文件的 run 命令，意外退出时自动重启
        /// </summary>
        private static void WritePlist(bool runAtLoad)
        {
            string self = Environment.ProcessPath;
            string logPath = Path.Combine(AppConstants.LogDirectory, MacConstants.LaunchdLogFileName);
            Directory.CreateDirectory(AppConstants.LogDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(MacConstants.LaunchAgentPlistPath));
            StringBuilder plist = new StringBuilder();
            plist.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            plist.AppendLine("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">");
            plist.AppendLine("<plist version=\"1.0\">");
            plist.AppendLine("<dict>");
            AppendKeyString(plist, "Label", MacConstants.LaunchAgentLabel);
            plist.AppendLine("  <key>ProgramArguments</key>");
            plist.AppendLine("  <array>");
            plist.AppendLine("    <string>" + Escape(self) + "</string>");
            plist.AppendLine("    <string>run</string>");
            plist.AppendLine("  </array>");
            plist.AppendLine("  <key>RunAtLoad</key>");
            plist.AppendLine(runAtLoad ? "  <true/>" : "  <false/>");
            // 意外退出（退出码非 0）时自动重启；正常停止不重启
            plist.AppendLine("  <key>KeepAlive</key>");
            plist.AppendLine("  <dict>");
            plist.AppendLine("    <key>SuccessfulExit</key>");
            plist.AppendLine("    <false/>");
            plist.AppendLine("  </dict>");
            AppendKeyString(plist, "ProcessType", "Background");
            // 自定义数据目录（测试或多实例时）需要传给后台服务
            string dataDirOverride = Environment.GetEnvironmentVariable(AppConstants.DataDirectoryEnvName);
            string configDirOverride = Environment.GetEnvironmentVariable(AppConstants.ClaudeConfigDirEnvName);
            if (!string.IsNullOrWhiteSpace(dataDirOverride) || !string.IsNullOrWhiteSpace(configDirOverride))
            {
                plist.AppendLine("  <key>EnvironmentVariables</key>");
                plist.AppendLine("  <dict>");
                if (!string.IsNullOrWhiteSpace(dataDirOverride))
                {
                    AppendKeyString(plist, AppConstants.DataDirectoryEnvName, dataDirOverride, "    ");
                }
                if (!string.IsNullOrWhiteSpace(configDirOverride))
                {
                    AppendKeyString(plist, AppConstants.ClaudeConfigDirEnvName, configDirOverride, "    ");
                }
                plist.AppendLine("  </dict>");
            }
            AppendKeyString(plist, "StandardOutPath", logPath);
            AppendKeyString(plist, "StandardErrorPath", logPath);
            plist.AppendLine("</dict>");
            plist.AppendLine("</plist>");
            File.WriteAllText(MacConstants.LaunchAgentPlistPath, plist.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// 写入一组 key + string
        /// </summary>
        private static void AppendKeyString(StringBuilder plist, string key, string value, string indent = "  ")
        {
            plist.AppendLine(indent + "<key>" + Escape(key) + "</key>");
            plist.AppendLine(indent + "<string>" + Escape(value) + "</string>");
        }

        /// <summary>
        /// XML 转义
        /// </summary>
        private static string Escape(string value)
        {
            return SecurityElement.Escape(value ?? string.Empty);
        }

        /// <summary>
        /// 当前用户的数字 ID（id -u）
        /// </summary>
        private static string GetUserId()
        {
            ProcessRunner.Run("/usr/bin/id", new List<string> { "-u" }, out string output);
            return string.IsNullOrWhiteSpace(output) ? "501" : output.Trim();
        }
    }
}
