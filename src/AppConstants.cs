using System;
using System.IO;

namespace ClaudePacProxy
{
    /// <summary>
    /// 全局常量定义
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class AppConstants
    {
        /// <summary>
        /// 程序显示名称
        /// </summary>
        public const string AppDisplayName = "Claude PAC 代理";

        /// <summary>
        /// 程序版本号
        /// </summary>
        public const string AppVersion = "1.2.0";

        /// <summary>
        /// 单实例互斥量名称（同一用户只允许运行一个实例）
        /// </summary>
        public const string SingleInstanceMutexName = "Local\\ClaudePacProxy_SingleInstance";

        /// <summary>
        /// 程序进程名（不含扩展名）
        /// </summary>
        public const string AppProcessName = "ClaudePacProxy";

        /// <summary>
        /// 命令行参数：彻底恢复默认（撤销接管并清除 Claude 托管设置）
        /// </summary>
        public const string RestoreArgument = "--restore";

        /// <summary>
        /// 发起网络请求时使用的 User-Agent
        /// </summary>
        public const string UserAgent = "ClaudePacProxy/1.0";

        /// <summary>
        /// 本地代理监听地址（只监听本机，外部设备无法访问）
        /// </summary>
        public const string ListenAddress = "127.0.0.1";

        /// <summary>
        /// 默认本地监听端口
        /// </summary>
        public const int DefaultListenPort = 18080;

        /// <summary>
        /// 脚本地址记录最多保留的条数（超出时删除最久未用的）
        /// </summary>
        public const int PacUrlHistoryMaxCount = 10;

        /// <summary>
        /// 默认的 NO_PROXY 列表（接管 Claude 时写入，这些地址不经过本地代理）；
        /// 只含本机地址，内网域名会经本地代理按 PAC 判定，需要绕过本地代理的域名可在配置文件中追加
        /// </summary>
        public const string DefaultNoProxy = "localhost,127.0.0.1,::1,.local";

        /// <summary>
        /// Claude 桌面应用的应用标识（AUMID），用于启动 Claude
        /// </summary>
        public const string DefaultClaudeAppId = "Claude_pzs8sxrjxfjjc!Claude";

        /// <summary>
        /// Claude 相关进程的进程名（桌面应用为 Claude.exe，会话进程为 claude.exe）
        /// </summary>
        public const string ClaudeProcessName = "Claude";

        /// <summary>
        /// Claude 桌面应用可执行文件路径中的特征片段
        /// </summary>
        public const string ClaudeDesktopPathMarker = "\\WindowsApps\\Claude_";

        /// <summary>
        /// Claude 桌面应用启动的会话进程（Claude Code CLI）路径中的特征片段
        /// </summary>
        public const string ClaudeSessionPathMarker = "\\Claude-Data\\";

        /// <summary>
        /// Claude Code 托管设置所在的注册表路径（HKCU）
        /// </summary>
        public const string ClaudePolicyRegistryPath = "SOFTWARE\\Policies\\ClaudeCode";

        /// <summary>
        /// Claude Code 托管设置的注册表值名称
        /// </summary>
        public const string ClaudePolicyValueName = "Settings";

        /// <summary>
        /// 托管设置 JSON 中环境变量节点的名称
        /// </summary>
        public const string PolicyEnvKey = "env";

        /// <summary>
        /// 环境变量名：HTTPS 代理
        /// </summary>
        public const string EnvHttpsProxy = "HTTPS_PROXY";

        /// <summary>
        /// 环境变量名：HTTP 代理
        /// </summary>
        public const string EnvHttpProxy = "HTTP_PROXY";

        /// <summary>
        /// 环境变量名：不走代理的地址列表
        /// </summary>
        public const string EnvNoProxy = "NO_PROXY";

        /// <summary>
        /// Claude 桌面版策略所在的注册表路径（HKCU 用户级；HKLM 下同名路径为机器级，存在时用户级被忽略）
        /// </summary>
        public const string DesktopPolicyRegistryPath = "SOFTWARE\\Policies\\Claude";

        /// <summary>
        /// Claude 桌面版策略：固定代理服务器地址（桌面版自身与其运行的所有会话都走这个代理，启动时读取一次）
        /// </summary>
        public const string DesktopEgressProxyValueName = "egressProxyUrl";

        /// <summary>
        /// Claude 桌面版策略：PAC 地址（与固定代理同时存在时优先于固定代理）
        /// </summary>
        public const string DesktopEgressPacValueName = "egressProxyPacUrl";

        /// <summary>
        /// 指定 Claude Code 配置目录的环境变量名（未设置时为用户目录下的 .claude）
        /// </summary>
        public const string ClaudeConfigDirEnvName = "CLAUDE_CONFIG_DIR";

        /// <summary>
        /// Claude Code 默认配置目录名（位于用户目录下）
        /// </summary>
        public const string ClaudeConfigDirName = ".claude";

        /// <summary>
        /// Claude Code 用户级设置文件名
        /// </summary>
        public const string CliSettingsFileName = "settings.json";

        /// <summary>
        /// 开机自启注册表路径（HKCU）
        /// </summary>
        public const string AutoStartRegistryPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

        /// <summary>
        /// 开机自启注册表值名称
        /// </summary>
        public const string AutoStartValueName = "ClaudePacProxy";

        /// <summary>
        /// Windows 代理设置页的地址
        /// </summary>
        public const string WindowsProxySettingsUri = "ms-settings:network-proxy";

        /// <summary>
        /// 自动检测（WPAD）发现 PAC 后，用于验证 PAC 能否执行的测试地址
        /// </summary>
        public const string WpadVerifyUrl = "http://www.msftconnecttest.com/connecttest.txt";

        /// <summary>
        /// HTTP 默认端口
        /// </summary>
        public const int DefaultHttpPort = 80;

        /// <summary>
        /// HTTPS 默认端口
        /// </summary>
        public const int DefaultHttpsPort = 443;

        /// <summary>
        /// SOCKS 代理默认端口（PAC 中的 SOCKS 条目未写端口时使用）
        /// </summary>
        public const int DefaultSocksPort = 1080;

        /// <summary>
        /// 连接上游（目标服务器或上游代理）的超时时间（毫秒）
        /// </summary>
        public const int ConnectTimeoutMs = 8000;

        /// <summary>
        /// 单个主机最多尝试的 IP 地址个数
        /// </summary>
        public const int MaxAddressesPerHost = 2;

        /// <summary>
        /// 读取请求头时的初始缓冲区大小（字节）
        /// </summary>
        public const int InitialHeaderBufferSize = 8192;

        /// <summary>
        /// 请求头最大字节数，超过则放弃该连接
        /// </summary>
        public const int MaxHeaderBytes = 64 * 1024;

        /// <summary>
        /// 双向转发数据时的缓冲区大小（字节）
        /// </summary>
        public const int CopyBufferSize = 81920;

        /// <summary>
        /// 一个方向的数据流结束后，等待另一个方向收尾的最长时间（毫秒）
        /// </summary>
        public const int PipeDrainTimeoutMs = 10000;

        /// <summary>
        /// 接受连接失败后的重试间隔（毫秒）
        /// </summary>
        public const int AcceptRetryDelayMs = 200;

        /// <summary>
        /// 监听队列长度
        /// </summary>
        public const int ListenBacklog = 512;

        /// <summary>
        /// 上游代理连接失败后的冷却时间（秒），冷却期内排到候选列表末尾
        /// </summary>
        public const int UpstreamCooldownSeconds = 60;

        /// <summary>
        /// PAC 判定结果的缓存时间（秒）
        /// </summary>
        public const int RouteCacheSeconds = 60;

        /// <summary>
        /// PAC 不可用时判定结果的缓存时间（秒）
        /// </summary>
        public const int RouteFailureCacheSeconds = 10;

        /// <summary>
        /// 判定结果缓存的最大条目数，超过后整体清空
        /// </summary>
        public const int RouteCacheMaxEntries = 2000;

        /// <summary>
        /// PAC 下载失败后，再次尝试下载前的等待时间（秒）
        /// </summary>
        public const int PacRetrySeconds = 30;

        /// <summary>
        /// 判断 PAC“最近失败”的时间窗口（秒），用于托盘图标显示异常
        /// </summary>
        public const int PacHealthWindowSeconds = 60;

        /// <summary>
        /// 判断上游“最近失败”的时间窗口（秒），用于托盘图标显示异常
        /// </summary>
        public const int UpstreamHealthWindowSeconds = 60;

        /// <summary>
        /// 判断“最近有连接被阻止”的时间窗口（秒），用于托盘图标显示红色
        /// </summary>
        public const int BlockRecentWindowSeconds = 60;

        /// <summary>
        /// 阻止提醒的最短间隔（分钟）：同一段持续阻止期间，两次提醒至少间隔这么久
        /// </summary>
        public const int BlockAlertIntervalMinutes = 10;

        /// <summary>
        /// 任意两次阻止提醒之间的最短间隔（秒），恢复后重新开始的一段也受此限制
        /// </summary>
        public const int BlockAlertMinGapSeconds = 120;

        /// <summary>
        /// 阻止提醒中最多列出的目标地址个数
        /// </summary>
        public const int BlockAlertMaxHosts = 3;

        /// <summary>
        /// 阻止提醒中的排查建议
        /// </summary>
        public const string BlockAlertHint = "请检查 VPN 是否已连接。点此打开日志。";

        /// <summary>
        /// 阻止连接时返回给 Claude 的状态码
        /// </summary>
        public const int BlockedStatusCode = 503;

        /// <summary>
        /// 阻止连接时返回给 Claude 的状态说明
        /// </summary>
        public const string BlockedStatusReason = "Service Unavailable";

        /// <summary>
        /// 系统代理设置的读取缓存时间（毫秒），保证在 Windows 中修改后约 1 秒内生效
        /// </summary>
        public const int SystemSettingsCacheMs = 1000;

        /// <summary>
        /// 自动检测（WPAD）成功结果的缓存时间（分钟）
        /// </summary>
        public const int WpadSuccessCacheMinutes = 30;

        /// <summary>
        /// 自动检测（WPAD）失败结果的缓存时间（分钟）
        /// </summary>
        public const int WpadFailureCacheMinutes = 5;

        /// <summary>
        /// WinHTTP 下载 PAC 的超时时间（毫秒）
        /// </summary>
        public const int PacDownloadTimeoutMs = 5000;

        /// <summary>
        /// PAC 来源：固定地址（始终使用地址记录中最近一次使用的脚本地址，不受 Windows“使用设置脚本”等开关影响）
        /// </summary>
        public const string PacSourceFixed = "Fixed";

        /// <summary>
        /// PAC 来源：跟随 Windows 代理设置（与浏览器一致，Windows 关掉 PAC 后 Claude 也直连）
        /// </summary>
        public const string PacSourceWindows = "Windows";

        /// <summary>
        /// 默认的 PAC 来源：固定地址
        /// </summary>
        public const string DefaultPacSource = PacSourceFixed;

        /// <summary>
        /// PAC 脚本中必有的函数名，用于判断下载到的内容是否为 PAC 脚本
        /// </summary>
        public const string PacFunctionName = "FindProxyForURL";

        /// <summary>
        /// PAC 脚本的最大字节数，超过则视为异常内容
        /// </summary>
        public const int PacMaxBytes = 4 * 1024 * 1024;

        /// <summary>
        /// PAC 文件的 MIME 类型
        /// </summary>
        public const string PacContentType = "application/x-ns-proxy-autoconfig";

        /// <summary>
        /// PAC 本地缓存目录名（位于数据目录下）
        /// </summary>
        public const string PacCacheDirectoryName = "pac-cache";

        /// <summary>
        /// PAC 本地缓存文件扩展名
        /// </summary>
        public const string PacCacheFileExtension = ".pac";

        /// <summary>
        /// PAC 本地缓存的更新间隔（分钟）：在线 PAC 可用时，距上次更新超过该时长就在后台重新下载一份
        /// </summary>
        public const int PacCacheRefreshMinutes = 60;

        /// <summary>
        /// PAC 本地缓存更新失败后的重试间隔（分钟）
        /// </summary>
        public const int PacCacheRetryMinutes = 5;

        /// <summary>
        /// 托盘状态刷新间隔（毫秒）
        /// </summary>
        public const int TrayRefreshIntervalMs = 3000;

        /// <summary>
        /// 启动后自动打开“使用设置脚本”的保障时长（秒）：此期间发现被关掉会重新打开，用于应对开机时其他程序清除系统代理
        /// </summary>
        public const int StartupScriptEnforceSeconds = 180;

        /// <summary>
        /// 启动保障期内自动打开“使用设置脚本”的最多次数，避免与其他程序反复争抢
        /// </summary>
        public const int StartupScriptMaxApplies = 3;

        /// <summary>
        /// 界面字体名称
        /// </summary>
        public const string UiFontName = "Microsoft YaHei UI";

        /// <summary>
        /// 托盘菜单字号（磅）
        /// </summary>
        public const float MenuFontSize = 10.5f;

        /// <summary>
        /// 对话框字号（磅）
        /// </summary>
        public const float DialogFontSize = 10f;

        /// <summary>
        /// 托盘提示文字的最大长度（.NET Framework 限制为 63 个字符）
        /// </summary>
        public const int TrayTextMaxLength = 63;

        /// <summary>
        /// 气泡通知的显示时长（毫秒）
        /// </summary>
        public const int BalloonTimeoutMs = 5000;

        /// <summary>
        /// 正常关闭 Claude 时的最长等待时间（毫秒）
        /// </summary>
        public const int ClaudeCloseWaitMs = 5000;

        /// <summary>
        /// 强制结束 Claude 后的最长等待时间（毫秒）
        /// </summary>
        public const int ClaudeKillWaitMs = 10000;

        /// <summary>
        /// Claude 进程全部退出后，重新启动前的等待时间（毫秒）
        /// </summary>
        public const int ClaudeRestartDelayMs = 1000;

        /// <summary>
        /// 日志保留天数
        /// </summary>
        public const int LogRetentionDays = 7;

        /// <summary>
        /// 日志文件名前缀
        /// </summary>
        public const string LogFilePrefix = "proxy-";

        /// <summary>
        /// 运行时数据目录名称（位于用户目录下）
        /// </summary>
        public const string DataDirectoryName = ".claude-pac-proxy";

        /// <summary>
        /// 配置文件名
        /// </summary>
        public const string ConfigFileName = "config.json";

        /// <summary>
        /// Claude 托管设置原值的备份文件名
        /// </summary>
        public const string RegistryBackupFileName = "claude-policy-backup.json";

        /// <summary>
        /// Claude 桌面版代理策略原值的备份文件名
        /// </summary>
        public const string DesktopEgressBackupFileName = "desktop-egress-backup.json";

        /// <summary>
        /// Claude Code 用户设置（settings.json）原内容的备份文件名
        /// </summary>
        public const string CliSettingsBackupFileName = "cli-settings-backup.json";

        /// <summary>
        /// 日志目录名
        /// </summary>
        public const string LogDirectoryName = "logs";

        /// <summary>
        /// 指定运行时数据目录的环境变量名（用于测试或多实例；未设置时为用户目录下的 .claude-pac-proxy）
        /// </summary>
        public const string DataDirectoryEnvName = "CLAUDE_PAC_PROXY_DATA_DIR";

        /// <summary>
        /// 运行时数据目录（配置、备份、日志、PAC 缓存）：设置了 CLAUDE_PAC_PROXY_DATA_DIR 时使用该目录，否则位于用户目录下
        /// </summary>
        public static string DataDirectory
        {
            get
            {
                // 指定运行时数据目录的环境变量
                string overridden = Environment.GetEnvironmentVariable(DataDirectoryEnvName);
                if (!string.IsNullOrWhiteSpace(overridden))
                {
                    return overridden.Trim();
                }
                // 数据目录位于用户目录下
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DataDirectoryName);
            }
        }

        /// <summary>
        /// 配置文件完整路径
        /// </summary>
        public static string ConfigFilePath
        {
            get
            {
                // 配置文件名
                return Path.Combine(DataDirectory, ConfigFileName);
            }
        }

        /// <summary>
        /// Claude 托管设置备份文件完整路径
        /// </summary>
        public static string RegistryBackupFilePath
        {
            get
            {
                // 备份文件名
                return Path.Combine(DataDirectory, RegistryBackupFileName);
            }
        }

        /// <summary>
        /// Claude 桌面版代理策略备份文件完整路径
        /// </summary>
        public static string DesktopEgressBackupFilePath
        {
            get
            {
                // 桌面版代理策略备份文件名
                return Path.Combine(DataDirectory, DesktopEgressBackupFileName);
            }
        }

        /// <summary>
        /// Claude Code 用户设置备份文件完整路径
        /// </summary>
        public static string CliSettingsBackupFilePath
        {
            get
            {
                // 用户设置备份文件名
                return Path.Combine(DataDirectory, CliSettingsBackupFileName);
            }
        }

        /// <summary>
        /// Claude Code 用户级设置文件完整路径：设置了 CLAUDE_CONFIG_DIR 时在该目录下，否则在用户目录的 .claude 下
        /// </summary>
        public static string CliSettingsFilePath
        {
            get
            {
                // 指定 Claude Code 配置目录的环境变量
                string configDir = Environment.GetEnvironmentVariable(ClaudeConfigDirEnvName);
                if (string.IsNullOrWhiteSpace(configDir))
                {
                    // 默认配置目录位于用户目录下
                    configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ClaudeConfigDirName);
                }
                // 用户级设置文件名
                return Path.Combine(configDir.Trim(), CliSettingsFileName);
            }
        }

        /// <summary>
        /// 日志目录完整路径
        /// </summary>
        public static string LogDirectory
        {
            get
            {
                // 日志目录名
                return Path.Combine(DataDirectory, LogDirectoryName);
            }
        }
    }
}
