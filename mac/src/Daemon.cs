using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS 后台服务（claude-pac-proxy run）：本地代理 + PAC 判定 + 阻止提醒，相当于 Windows 版的托盘程序去掉界面。
    /// 每隔几秒：检查配置文件变化并立即生效、写入状态文件、检查接管值是否被其他程序改掉、按频率限制弹出阻止提醒。
    /// 收到退出信号时撤销“CLI 用户设置”接管（与 Windows 版退出时撤销一致）；托管策略需要管理员权限，保持不动。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public class Daemon
    {
        /// <summary>
        /// 收到退出信号后置位
        /// </summary>
        private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);

        /// <summary>
        /// 上一次检查时各接管方式是否生效（用于发现接管值被其他程序改掉）
        /// </summary>
        private readonly Dictionary<TakeoverKind, bool> lastSeenActive = new Dictionary<TakeoverKind, bool>();

        /// <summary>
        /// 当前配置（配置文件变化时整体替换）
        /// </summary>
        private volatile AppConfig config;

        /// <summary>
        /// 配置文件上次的修改时间
        /// </summary>
        private DateTime configStamp;

        /// <summary>
        /// 路线判定器
        /// </summary>
        private MacPacResolver resolver;

        /// <summary>
        /// 运行统计
        /// </summary>
        private ProxyStats stats;

        /// <summary>
        /// 阻止记录与提醒限频
        /// </summary>
        private BlockMonitor blockMonitor;

        /// <summary>
        /// 本地代理
        /// </summary>
        private LocalProxyServer server;

        /// <summary>
        /// 启动时间
        /// </summary>
        private DateTime startedAt;

        /// <summary>
        /// 前台运行，直到收到退出信号；返回进程退出码
        /// </summary>
        public int Run()
        {
            startedAt = DateTime.Now;
            AppLogger.Info("后台服务启动，版本 " + MacConstants.MacVersion + "，路径 " + Environment.ProcessPath + "，进程 " + Environment.ProcessId);
            config = AppConfigStore.Load();
            configStamp = GetConfigStamp();
            try
            {
                resolver = new MacPacResolver(new CfNetworkPacEvaluator());
            }
            catch (Exception ex)
            {
                AppLogger.Error("加载 CFNetwork 失败（本程序只能在 macOS 上运行）", ex);
                Console.Error.WriteLine("无法加载 CFNetwork：" + ex.Message);
                return 1;
            }
            resolver.UpdateOptions(config.ClaudePacUrl, config.PacCacheEnabled);
            stats = new ProxyStats();
            // 阻止提醒中的排查建议（macOS）
            blockMonitor = new BlockMonitor(MacConstants.BlockAlertHint);
            server = new LocalProxyServer(resolver, stats, blockMonitor, () => config.FallbackDirect, () => config.BlockWhenPacFails);
            if (!server.Start(config.ListenPort))
            {
                Console.Error.WriteLine("本地代理无法监听端口 " + config.ListenPort + "：" + server.LastStartError + "（可能已有一个后台服务在运行）");
                return 1;
            }
            RestoreTakeoversAtStartup();
            using (PosixSignalRegistration term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal))
            using (PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal))
            using (PosixSignalRegistration hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnSignal))
            {
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                Console.WriteLine("后台服务已启动：" + AppConstants.ListenAddress + ":" + config.ListenPort + "（按 Ctrl+C 停止）");
                Tick();
                // 定时刷新状态、检查配置与提醒的间隔
                while (!stopEvent.Wait(MacConstants.DaemonTickMs))
                {
                    Tick();
                }
            }
            Shutdown();
            return 0;
        }

        /// <summary>
        /// 收到 SIGTERM / SIGINT / SIGHUP：取消默认处理，改为正常退出
        /// </summary>
        private void OnSignal(PosixSignalContext context)
        {
            context.Cancel = true;
            AppLogger.Info("收到信号 " + context.Signal + "，后台服务准备退出");
            stopEvent.Set();
        }

        /// <summary>
        /// 未处理异常：程序即将退出，先撤销 CLI 用户设置接管，避免 CLI 指向一个没有程序监听的端口
        /// </summary>
        private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            AppLogger.Error("发生未处理异常，后台服务即将退出", e.ExceptionObject as Exception);
            RevertUserTakeover();
        }

        /// <summary>
        /// 一次定时处理
        /// </summary>
        private void Tick()
        {
            try
            {
                ReloadConfigIfChanged();
                WriteStatus();
                DetectExternalTakeoverChanges();
                ShowDueBlockAlert();
            }
            catch (Exception ex)
            {
                AppLogger.Error("后台服务定时处理失败", ex);
            }
        }

        /// <summary>
        /// 启动时按配置恢复接管：CLI 用户设置直接写入；托管策略需要管理员权限，未生效时只提醒
        /// </summary>
        private void RestoreTakeoversAtStartup()
        {
            AppConfig current = config;
            if (current.CliSettingsEnabled && !MacTakeovers.IsActive(MacTakeovers.CliSettings, current.ListenPort))
            {
                if (!MacTakeovers.Apply(MacTakeovers.CliSettings, true, current, out string error))
                {
                    AppLogger.Warn("启动时恢复 CLI 用户设置接管失败：" + error);
                }
            }
            if (current.TakeoverEnabled && !MacTakeovers.IsActive(MacTakeovers.Policy, current.ListenPort))
            {
                AppLogger.Warn("配置中开启了托管策略接管，但托管设置文件没有指向本地代理");
                MacNotifier.Show("托管策略没有生效", "运行 claude-pac-proxy takeover policy on 重新写入（需要管理员密码）。");
            }
            foreach (ITakeoverMechanism mechanism in MacTakeovers.All)
            {
                lastSeenActive[mechanism.Kind] = MacTakeovers.IsActive(mechanism, current.ListenPort);
            }
        }

        /// <summary>
        /// 配置文件修改后重新读取并立即生效（端口变化需要重启服务）
        /// </summary>
        private void ReloadConfigIfChanged()
        {
            DateTime stamp = GetConfigStamp();
            if (stamp == configStamp)
            {
                return;
            }
            configStamp = stamp;
            AppConfig previous = config;
            AppConfig latest = AppConfigStore.Load();
            if (latest.ListenPort != previous.ListenPort)
            {
                AppLogger.Warn("配置中的端口改为 " + latest.ListenPort + "，需要重启后台服务才生效，当前仍监听 " + previous.ListenPort);
                latest.ListenPort = previous.ListenPort;
            }
            config = latest;
            resolver.UpdateOptions(latest.ClaudePacUrl, latest.PacCacheEnabled);
            if (latest.BlockWhenPacFails != previous.BlockWhenPacFails)
            {
                AppLogger.Info("PAC 走不通时阻止连接：" + (latest.BlockWhenPacFails ? "开启" : "关闭"));
            }
            // 配置变化后重新记录接管状态，避免把用户主动关闭当成“被其他程序改掉”
            foreach (ITakeoverMechanism mechanism in MacTakeovers.All)
            {
                lastSeenActive[mechanism.Kind] = MacTakeovers.IsActive(mechanism, latest.ListenPort);
            }
        }

        /// <summary>
        /// 写入状态文件
        /// </summary>
        private void WriteStatus()
        {
            DaemonStatus status = new DaemonStatus
            {
                Pid = Environment.ProcessId,
                Port = config.ListenPort,
                StartedAt = startedAt,
                UpdatedAt = DateTime.Now,
                TotalConnections = stats.TotalConnections,
                FailedConnections = stats.FailedConnections,
                BlockedConnections = blockMonitor.TotalBlocked,
                // 判断“最近有连接被阻止”的时间窗口
                BlockingRecently = blockMonitor.HasRecentBlock(AppConstants.BlockRecentWindowSeconds),
                // 判断上游“最近失败”的时间窗口
                FailingRecently = stats.HasRecentFailure(AppConstants.UpstreamHealthWindowSeconds),
                PacRecentlyFailed = resolver.PacRecentlyFailed,
                PacCacheRecentlyUsed = resolver.PacCacheRecentlyUsed,
                LastPacError = resolver.LastPacError
            };
            status.Save();
        }

        /// <summary>
        /// 发现接管值被其他程序改掉时，只记录日志并提醒，不自动写回（与 Windows 版一致）
        /// </summary>
        private void DetectExternalTakeoverChanges()
        {
            AppConfig current = config;
            foreach (ITakeoverMechanism mechanism in MacTakeovers.All)
            {
                bool active = MacTakeovers.IsActive(mechanism, current.ListenPort);
                lastSeenActive.TryGetValue(mechanism.Kind, out bool lastSeen);
                lastSeenActive[mechanism.Kind] = active;
                if (!lastSeen || active || !current.IsTakeoverEnabled(mechanism.Kind))
                {
                    continue;
                }
                AppLogger.Warn("检测到接管值被其他程序修改（" + mechanism.ShortName + "，本程序未做任何写入），当前值：" + mechanism.DescribeCurrentValue());
                string command = mechanism.Kind == TakeoverKind.Policy ? "takeover policy on" : "takeover cli on";
                MacNotifier.Show("接管被其他程序改掉了（" + mechanism.ShortName + "）", "详情已记入日志。运行 claude-pac-proxy " + command + " 可重新写入。");
            }
        }

        /// <summary>
        /// 有到期的阻止提醒时弹出系统通知（频率由 BlockMonitor 控制）
        /// </summary>
        private void ShowDueBlockAlert()
        {
            if (blockMonitor.TryTakeAlert(out string title, out string text))
            {
                MacNotifier.Show(title, text);
            }
        }

        /// <summary>
        /// 正常退出：停止本地代理，撤销 CLI 用户设置接管（配置中的选择保留，下次启动恢复），删除状态文件
        /// </summary>
        private void Shutdown()
        {
            server.Stop();
            RevertUserTakeover();
            DaemonStatus.Delete();
            AppLogger.Info("后台服务已退出");
        }

        /// <summary>
        /// 撤销 CLI 用户设置接管（不需要管理员权限的那一种）；失败只记日志
        /// </summary>
        private void RevertUserTakeover()
        {
            try
            {
                MacTakeovers.CliSettings.Disable(config.ListenPort);
            }
            catch (Exception ex)
            {
                AppLogger.Error("撤销 CLI 用户设置接管失败", ex);
            }
        }

        /// <summary>
        /// 配置文件的修改时间（不存在时为最小值）
        /// </summary>
        private static DateTime GetConfigStamp()
        {
            string path = AppConstants.ConfigFilePath;
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
    }
}
