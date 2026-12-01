using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// 程序配置（保存在数据目录的 config.json 中，可手工编辑）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class AppConfig
    {
        /// <summary>
        /// 本地代理监听端口
        /// </summary>
        public int ListenPort { get; set; }

        /// <summary>
        /// 用过的 PAC 脚本地址记录（最近使用的在最前），“编辑脚本地址”的下拉列表来自这里
        /// </summary>
        public List<string> PacUrlHistory { get; set; }

        /// <summary>
        /// 接管 Claude 时写入的 NO_PROXY（这些地址不经过本地代理，直接连接）
        /// </summary>
        public string NoProxy { get; set; }

        /// <summary>
        /// PAC 给出的代理全部连不上时，是否兜底直连
        /// </summary>
        public bool FallbackDirect { get; set; }

        /// <summary>
        /// 是否用 Claude Code 托管策略接管（桌面版 Code 会话 + CLI；程序启动时按此恢复接管状态）
        /// </summary>
        public bool TakeoverEnabled { get; set; }

        /// <summary>
        /// 是否用 Claude 桌面版代理策略（egressProxyUrl）接管桌面版全部流量（程序启动时按此恢复）
        /// </summary>
        public bool DesktopEgressEnabled { get; set; }

        /// <summary>
        /// 是否在 Claude Code 用户设置（settings.json）中写入代理来接管 CLI（程序启动时按此恢复）
        /// </summary>
        public bool CliSettingsEnabled { get; set; }

        /// <summary>
        /// Claude 桌面应用的应用标识（AUMID）
        /// </summary>
        public string ClaudeAppId { get; set; }

        /// <summary>
        /// 本程序启动时是否自动打开 Windows 的“使用设置脚本”
        /// </summary>
        public bool AutoEnableScriptOnStartup { get; set; }

        /// <summary>
        /// Claude 使用的 PAC 来源：Fixed（固定地址，不受 Windows 开关影响）或 Windows（跟随 Windows 代理设置）
        /// </summary>
        public string PacSource { get; set; }

        /// <summary>
        /// 脚本地址下载不到时，是否改用本地缓存的上一份 PAC
        /// </summary>
        public bool PacCacheEnabled { get; set; }

        /// <summary>
        /// Claude 专用的固定脚本地址（PAC 来源为固定地址时使用，与 Windows 的脚本地址互相独立）
        /// </summary>
        public string ClaudePacUrl { get; set; }

        /// <summary>
        /// PAC 走不通时是否阻止连接（不直连）：PAC 拿不到、没设置，或 PAC 给出的代理全部连不上时，
        /// 直接拒绝请求，不再直连；PAC 自己判定为 DIRECT 的地址不受影响。开启后 FallbackDirect 不起作用
        /// </summary>
        public bool BlockWhenPacFails { get; set; }

        /// <summary>
        /// 构造配置对象，并为后来新增的字段设置默认值（旧配置文件中没有这些字段时，读取后保持这里的默认值）
        /// </summary>
        public AppConfig()
        {
            // 默认的 PAC 来源：固定地址
            PacSource = AppConstants.DefaultPacSource;
            // 默认开启 PAC 本地缓存
            PacCacheEnabled = true;
            // 默认开启：PAC 走不通时阻止连接，不直连
            BlockWhenPacFails = true;
        }

        /// <summary>
        /// PAC 来源是否为固定地址
        /// </summary>
        public bool IsFixedPacSource()
        {
            // PAC 来源：固定地址
            return string.Equals(PacSource, AppConstants.PacSourceFixed, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 指定接管方式是否开启
        /// </summary>
        public bool IsTakeoverEnabled(TakeoverKind kind)
        {
            switch (kind)
            {
                // Claude Code 托管策略
                case TakeoverKind.Policy:
                    return TakeoverEnabled;
                // 桌面版代理策略
                case TakeoverKind.DesktopEgress:
                    return DesktopEgressEnabled;
                // Claude Code 用户设置
                case TakeoverKind.CliSettings:
                    return CliSettingsEnabled;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 设置指定接管方式是否开启
        /// </summary>
        public void SetTakeoverEnabled(TakeoverKind kind, bool enabled)
        {
            switch (kind)
            {
                // Claude Code 托管策略
                case TakeoverKind.Policy:
                    TakeoverEnabled = enabled;
                    break;
                // 桌面版代理策略
                case TakeoverKind.DesktopEgress:
                    DesktopEgressEnabled = enabled;
                    break;
                // Claude Code 用户设置
                case TakeoverKind.CliSettings:
                    CliSettingsEnabled = enabled;
                    break;
            }
        }

        /// <summary>
        /// 是否开启了任意一种接管方式
        /// </summary>
        public bool AnyTakeoverEnabled()
        {
            foreach (TakeoverKind kind in Enum.GetValues(typeof(TakeoverKind)))
            {
                if (IsTakeoverEnabled(kind))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 创建默认配置
        /// </summary>
        public static AppConfig CreateDefault()
        {
            AppConfig config = new AppConfig();
            // 默认监听端口
            config.ListenPort = AppConstants.DefaultListenPort;
            config.PacUrlHistory = new List<string>();
            // 默认 NO_PROXY 列表
            config.NoProxy = AppConstants.DefaultNoProxy;
            config.FallbackDirect = true;
            config.TakeoverEnabled = false;
            // 默认 Claude 应用标识
            config.ClaudeAppId = AppConstants.DefaultClaudeAppId;
            config.AutoEnableScriptOnStartup = false;
            return config;
        }

        /// <summary>
        /// 用默认值补齐缺失或非法的字段
        /// </summary>
        public void Normalize()
        {
            if (ListenPort <= 0 || ListenPort > 65535)
            {
                // 端口非法时使用默认端口
                ListenPort = AppConstants.DefaultListenPort;
            }
            NormalizePacUrlHistory();
            if (string.IsNullOrWhiteSpace(NoProxy))
            {
                // 默认 NO_PROXY 列表
                NoProxy = AppConstants.DefaultNoProxy;
            }
            if (string.IsNullOrWhiteSpace(ClaudeAppId))
            {
                // 默认 Claude 应用标识
                ClaudeAppId = AppConstants.DefaultClaudeAppId;
            }
            NormalizePacSource();
            ClaudePacUrl = string.IsNullOrWhiteSpace(ClaudePacUrl) ? null : ClaudePacUrl.Trim();
        }

        /// <summary>
        /// 整理 PAC 来源：统一为标准写法，无法识别时使用默认值
        /// </summary>
        private void NormalizePacSource()
        {
            if (IsFixedPacSource())
            {
                // PAC 来源：固定地址
                PacSource = AppConstants.PacSourceFixed;
                return;
            }
            // PAC 来源：跟随 Windows 代理设置
            if (string.Equals(PacSource, AppConstants.PacSourceWindows, StringComparison.OrdinalIgnoreCase))
            {
                PacSource = AppConstants.PacSourceWindows;
                return;
            }
            // 无法识别时使用默认的 PAC 来源
            PacSource = AppConstants.DefaultPacSource;
        }

        /// <summary>
        /// 最近一次使用的脚本地址；没有记录时返回 null
        /// </summary>
        public string GetLatestPacUrl()
        {
            if (PacUrlHistory == null || PacUrlHistory.Count == 0)
            {
                return null;
            }
            return PacUrlHistory[0];
        }

        /// <summary>
        /// 记住一个脚本地址：放到记录最前面（已存在则移到最前），超出上限时删除最久未用的
        /// </summary>
        public void RememberPacUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return;
            }
            string trimmed = url.Trim();
            ForgetPacUrl(trimmed);
            PacUrlHistory.Insert(0, trimmed);
            NormalizePacUrlHistory();
        }

        /// <summary>
        /// 从记录中删除一个脚本地址（不区分大小写），返回是否删除了
        /// </summary>
        public bool ForgetPacUrl(string url)
        {
            if (PacUrlHistory == null)
            {
                PacUrlHistory = new List<string>();
            }
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }
            string trimmed = url.Trim();
            return PacUrlHistory.RemoveAll(item => IsSamePacUrl(item, trimmed)) > 0;
        }

        /// <summary>
        /// 判断两个脚本地址是否相同（忽略首尾空白与大小写）
        /// </summary>
        public static bool IsSamePacUrl(string left, string right)
        {
            if (left == null || right == null)
            {
                return false;
            }
            return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 整理地址记录：去掉空白项和重复项（保留靠前的），最多保留规定条数
        /// </summary>
        private void NormalizePacUrlHistory()
        {
            List<string> cleaned = new List<string>();
            if (PacUrlHistory != null)
            {
                foreach (string item in PacUrlHistory)
                {
                    if (string.IsNullOrWhiteSpace(item) || cleaned.Exists(existing => IsSamePacUrl(existing, item)))
                    {
                        continue;
                    }
                    cleaned.Add(item.Trim());
                }
            }
            // 地址记录最多保留的条数
            if (cleaned.Count > AppConstants.PacUrlHistoryMaxCount)
            {
                cleaned.RemoveRange(AppConstants.PacUrlHistoryMaxCount, cleaned.Count - AppConstants.PacUrlHistoryMaxCount);
            }
            PacUrlHistory = cleaned;
        }
    }
}
