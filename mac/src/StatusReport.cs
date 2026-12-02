using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// 生成状态说明（命令 status 与交互菜单顶部共用），内容对应 Windows 版托盘菜单的三行状态与各开关
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class StatusReport
    {
        /// <summary>
        /// 生成多行状态说明
        /// </summary>
        public static List<string> Build(AppConfig config)
        {
            List<string> lines = new List<string>();
            lines.Add(AppConstants.AppDisplayName + " " + MacConstants.MacVersion + "（macOS）");
            DaemonStatus status = DaemonStatus.LoadRunning();
            lines.Add("状态：" + DescribeDaemon(status, config));
            lines.Add("Claude：固定脚本地址 · 本地缓存 " + OnOff(config.PacCacheEnabled) + " · 走不通时" + (config.BlockWhenPacFails ? "阻止" : "直连") + DescribePacHealth(status));
            lines.Add("地址：" + (config.ClaudePacUrl ?? "未设置（运行 claude-pac-proxy pac set <地址> 设置）") + DescribeCache(config));
            lines.Add("接管：" + DescribeTakeover(config, MacTakeovers.Policy) + " · " + DescribeTakeover(config, MacTakeovers.CliSettings));
            lines.Add("开机自启：" + OnOff(LaunchAgentManager.IsAutoStartEnabled()));
            return lines;
        }

        /// <summary>
        /// 某种接管方式的状态：已生效 / 未开启 / 已被改动（配置开启但值不对）
        /// </summary>
        public static string DescribeTakeover(AppConfig config, ITakeoverMechanism mechanism)
        {
            bool active = MacTakeovers.IsActive(mechanism, config.ListenPort);
            string state;
            if (active)
            {
                state = "已生效";
            }
            else if (config.IsTakeoverEnabled(mechanism.Kind))
            {
                state = "已被改动，需重新开启";
            }
            else
            {
                state = "未开启";
            }
            return mechanism.ShortName + " " + state;
        }

        /// <summary>
        /// 后台服务状态
        /// </summary>
        private static string DescribeDaemon(DaemonStatus status, AppConfig config)
        {
            if (status == null)
            {
                return "后台服务未运行（运行 claude-pac-proxy start 启动）· 端口 " + config.ListenPort;
            }
            TimeSpan uptime = DateTime.Now - status.StartedAt;
            string text = "后台服务运行中（进程 " + status.Pid + "，已运行 " + FormatDuration(uptime) + "）· 端口 " + status.Port
                + " · 连接 " + status.TotalConnections + "（失败 " + status.FailedConnections + (status.BlockedConnections > 0 ? "，阻止 " + status.BlockedConnections : string.Empty) + "）";
            if (status.BlockingRecently)
            {
                text += " · 正在阻止连接，见日志";
            }
            else if (status.FailingRecently)
            {
                text += " · 有异常，见日志";
            }
            return text;
        }

        /// <summary>
        /// PAC 健康状况（来自后台服务）
        /// </summary>
        private static string DescribePacHealth(DaemonStatus status)
        {
            if (status == null)
            {
                return string.Empty;
            }
            if (status.PacRecentlyFailed)
            {
                return " · PAC 下载失败";
            }
            return status.PacCacheRecentlyUsed ? " · 在线 PAC 不可用，正在用缓存" : string.Empty;
        }

        /// <summary>
        /// 本地缓存时间
        /// </summary>
        private static string DescribeCache(AppConfig config)
        {
            if (!config.PacCacheEnabled || config.ClaudePacUrl == null)
            {
                return string.Empty;
            }
            DateTime? cachedAt = PacCacheFiles.GetCacheTime(config.ClaudePacUrl);
            return cachedAt.HasValue ? "（缓存保存于 " + cachedAt.Value.ToString("yyyy-MM-dd HH:mm") + "）" : "（缓存：暂无，在线 PAC 可用后自动保存）";
        }

        /// <summary>
        /// 时长的简短写法
        /// </summary>
        private static string FormatDuration(TimeSpan span)
        {
            if (span.TotalMinutes < 1)
            {
                return (int)span.TotalSeconds + " 秒";
            }
            if (span.TotalHours < 1)
            {
                return (int)span.TotalMinutes + " 分钟";
            }
            if (span.TotalDays < 1)
            {
                return (int)span.TotalHours + " 小时";
            }
            return (int)span.TotalDays + " 天";
        }

        /// <summary>
        /// 开关的文字
        /// </summary>
        public static string OnOff(bool value)
        {
            return value ? "开" : "关";
        }
    }
}
