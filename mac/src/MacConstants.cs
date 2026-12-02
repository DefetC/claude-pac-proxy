using System;
using System.IO;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS 版专用常量（与 Windows 版共用的常量在 AppConstants 中）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class MacConstants
    {
        /// <summary>
        /// macOS 版版本号
        /// </summary>
        public const string MacVersion = "1.3.0";

        /// <summary>
        /// 命令名（安装后在终端中输入的名字）
        /// </summary>
        public const string CommandName = "claude-pac-proxy";

        /// <summary>
        /// launchd 后台服务标识
        /// </summary>
        public const string LaunchAgentLabel = "io.github.defetc.claude-pac-proxy";

        /// <summary>
        /// Claude Code 托管设置目录（macOS，系统级，写入需要管理员权限）
        /// </summary>
        public const string ManagedSettingsDirectory = "/Library/Application Support/ClaudeCode";

        /// <summary>
        /// Claude Code 托管设置文件名
        /// </summary>
        public const string ManagedSettingsFileName = "managed-settings.json";

        /// <summary>
        /// 托管设置原内容的备份文件名（与托管设置放在同一目录，属主为 root）
        /// </summary>
        public const string ManagedSettingsBackupFileName = ".claude-pac-proxy-backup.json";

        /// <summary>
        /// 后台服务状态文件名（位于数据目录，命令行读取它显示运行状态）
        /// </summary>
        public const string StatusFileName = "status.json";

        /// <summary>
        /// launchd 标准输出与错误输出写入的日志文件名
        /// </summary>
        public const string LaunchdLogFileName = "launchd.log";

        /// <summary>
        /// 后台服务刷新状态文件、检查配置变化与提醒的间隔（毫秒）
        /// </summary>
        public const int DaemonTickMs = 2000;

        /// <summary>
        /// 状态文件超过多久未更新即认为后台服务已停止（秒）
        /// </summary>
        public const int StatusStaleSeconds = 10;

        /// <summary>
        /// 在线 PAC 脚本下载成功后，多久重新下载一次（分钟）
        /// </summary>
        public const int PacScriptRefreshMinutes = 10;

        /// <summary>
        /// 执行一次 PAC 的最长时间（毫秒），防止脚本死循环卡住请求
        /// </summary>
        public const int PacEvaluateTimeoutMs = 5000;

        /// <summary>
        /// 内部命令：以管理员身份修改托管设置（由 sudo 调用，不对用户公开）
        /// </summary>
        public const string PrivilegedCommand = "__policy-apply";

        /// <summary>
        /// Claude 桌面版的应用名称
        /// </summary>
        public const string ClaudeDesktopAppName = "Claude";

        /// <summary>
        /// 等待 Claude 桌面版退出的最长时间（毫秒）
        /// </summary>
        public const int ClaudeQuitWaitMs = 10000;

        /// <summary>
        /// 阻止提醒中的排查建议（macOS 通知不能点击打开日志，改为提示命令）
        /// </summary>
        public const string BlockAlertHint = "请检查 VPN 是否已连接。运行 claude-pac-proxy logs 查看日志。";

        /// <summary>
        /// 推荐的安装目录（位于用户目录下，无需管理员权限）
        /// </summary>
        public static string InstallDirectory
        {
            get
            {
                // 用户目录下的 .local/bin
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin");
            }
        }

        /// <summary>
        /// Claude Code 托管设置文件完整路径
        /// </summary>
        public static string ManagedSettingsFilePath
        {
            get
            {
                // 托管设置目录与文件名
                return Path.Combine(ManagedSettingsDirectory, ManagedSettingsFileName);
            }
        }

        /// <summary>
        /// 托管设置备份文件完整路径
        /// </summary>
        public static string ManagedSettingsBackupFilePath
        {
            get
            {
                // 托管设置目录与备份文件名
                return Path.Combine(ManagedSettingsDirectory, ManagedSettingsBackupFileName);
            }
        }

        /// <summary>
        /// launchd 后台服务配置文件完整路径（~/Library/LaunchAgents）
        /// </summary>
        public static string LaunchAgentPlistPath
        {
            get
            {
                // 当前用户的 LaunchAgents 目录与服务标识
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", LaunchAgentLabel + ".plist");
            }
        }

        /// <summary>
        /// 后台服务状态文件完整路径
        /// </summary>
        public static string StatusFilePath
        {
            get
            {
                // 数据目录与状态文件名
                return Path.Combine(AppConstants.DataDirectory, StatusFileName);
            }
        }
    }
}
