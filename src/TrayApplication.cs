using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClaudePacProxy
{
    /// <summary>
    /// 托盘主程序：托盘图标、右键菜单、状态刷新，串联本地代理、接管 Claude、Windows 代理设置与 Claude 启停
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class TrayApplication : ApplicationContext
    {
        /// <summary>
        /// 程序配置
        /// </summary>
        private readonly AppConfig config;

        /// <summary>
        /// 路线判定器
        /// </summary>
        private readonly PacResolver resolver;

        /// <summary>
        /// 运行统计
        /// </summary>
        private readonly ProxyStats stats;

        /// <summary>
        /// 阻止记录与提醒限频
        /// </summary>
        private readonly BlockMonitor blockMonitor;

        /// <summary>
        /// 本地代理
        /// </summary>
        private readonly LocalProxyServer server;

        /// <summary>
        /// 托盘图标
        /// </summary>
        private readonly NotifyIcon notifyIcon;

        /// <summary>
        /// 状态刷新定时器
        /// </summary>
        private readonly System.Windows.Forms.Timer refreshTimer;

        /// <summary>
        /// 图标：已接管且正常
        /// </summary>
        private readonly Icon iconActive;

        /// <summary>
        /// 图标：未接管
        /// </summary>
        private readonly Icon iconInactive;

        /// <summary>
        /// 图标：已接管但有异常
        /// </summary>
        private readonly Icon iconWarning;

        /// <summary>
        /// 图标：本地代理未运行
        /// </summary>
        private readonly Icon iconError;

        /// <summary>
        /// 菜单项：状态行
        /// </summary>
        private ToolStripMenuItem statusItem;

        /// <summary>
        /// 菜单项：Windows 代理设置状态行
        /// </summary>
        private ToolStripMenuItem windowsStatusItem;

        /// <summary>
        /// 菜单项：三种接管方式，键为接管方式
        /// </summary>
        private readonly Dictionary<TakeoverKind, ToolStripMenuItem> takeoverItems = new Dictionary<TakeoverKind, ToolStripMenuItem>();

        /// <summary>
        /// 菜单项：使用设置脚本
        /// </summary>
        private ToolStripMenuItem useScriptItem;

        /// <summary>
        /// 菜单项：自动检测设置
        /// </summary>
        private ToolStripMenuItem autoDetectItem;

        /// <summary>
        /// 菜单项：启动或重启 Claude
        /// </summary>
        private ToolStripMenuItem claudeItem;

        /// <summary>
        /// 菜单项：开机自启
        /// </summary>
        private ToolStripMenuItem autoStartItem;

        /// <summary>
        /// 点击气泡通知时要执行的操作
        /// </summary>
        private Action pendingBalloonAction;

        /// <summary>
        /// 当前显示的图标
        /// </summary>
        private Icon currentIcon;

        /// <summary>
        /// 上一次刷新时各接管方式是否生效（用于发现接管值被其他程序改掉），键为接管方式
        /// </summary>
        private readonly Dictionary<TakeoverKind, bool> lastSeenTakeoverActive = new Dictionary<TakeoverKind, bool>();

        /// <summary>
        /// 是否由本程序主动暂停了接管（注销/关机时撤销），此时接管消失不算异常
        /// </summary>
        private bool takeoverSuspendedBySelf;

        /// <summary>
        /// 菜单项：启动时自动打开“使用设置脚本”
        /// </summary>
        private ToolStripMenuItem autoEnableScriptItem;

        /// <summary>
        /// 菜单项：Claude 分流规则状态行
        /// </summary>
        private ToolStripMenuItem pacStatusItem;

        /// <summary>
        /// 菜单项：PAC 来源——固定脚本地址
        /// </summary>
        private ToolStripMenuItem fixedSourceItem;

        /// <summary>
        /// 菜单项：PAC 来源——跟随 Windows 代理设置
        /// </summary>
        private ToolStripMenuItem windowsSourceItem;

        /// <summary>
        /// 菜单项：当前使用的脚本地址（只显示）
        /// </summary>
        private ToolStripMenuItem pacUrlInfoItem;

        /// <summary>
        /// 菜单项：下载不到时使用本地缓存
        /// </summary>
        private ToolStripMenuItem pacCacheItem;

        /// <summary>
        /// 菜单项：本地缓存时间（只显示）
        /// </summary>
        private ToolStripMenuItem pacCacheInfoItem;

        /// <summary>
        /// 菜单项：PAC 走不通时阻止连接（不直连）
        /// </summary>
        private ToolStripMenuItem blockWhenPacFailsItem;

        /// <summary>
        /// 本程序的启动时间（用于计算启动保障期）
        /// </summary>
        private readonly DateTime startedAt = DateTime.Now;

        /// <summary>
        /// 启动保障期内已自动打开“使用设置脚本”的次数
        /// </summary>
        private int startupScriptApplyCount;

        /// <summary>
        /// 启动保障是否已结束（超时、达到次数上限或用户手动开关过）
        /// </summary>
        private bool startupScriptEnforcementEnded;

        /// <summary>
        /// 构造托盘程序：读取配置、启动本地代理、按配置恢复接管状态
        /// </summary>
        public TrayApplication()
        {
            config = AppConfigStore.Load();
            resolver = new PacResolver();
            stats = new ProxyStats();
            blockMonitor = new BlockMonitor();
            server = new LocalProxyServer(resolver, stats, blockMonitor, IsFallbackDirectEnabled, IsBlockWhenPacFailsEnabled);
            SeedPacUrlHistory();
            SeedClaudePacUrl();
            PushPacOptions();

            // 已接管且正常：绿色
            iconActive = TrayIconFactory.Create(TrayIconFactory.ActiveColor);
            // 未接管：灰色
            iconInactive = TrayIconFactory.Create(TrayIconFactory.InactiveColor);
            // 已接管但有异常：黄色
            iconWarning = TrayIconFactory.Create(TrayIconFactory.WarningColor);
            // 本地代理未运行或正在阻止连接：红色
            iconError = TrayIconFactory.Create(TrayIconFactory.ErrorColor);

            notifyIcon = new NotifyIcon();
            notifyIcon.Icon = iconInactive;
            currentIcon = iconInactive;
            // 程序显示名称
            notifyIcon.Text = AppConstants.AppDisplayName;
            notifyIcon.ContextMenuStrip = BuildMenu();
            notifyIcon.MouseUp += OnNotifyIconMouseUp;
            notifyIcon.BalloonTipClicked += OnBalloonTipClicked;
            notifyIcon.Visible = true;

            StartServerAndRestoreTakeover();

            refreshTimer = new System.Windows.Forms.Timer();
            // 托盘状态刷新间隔
            refreshTimer.Interval = AppConstants.TrayRefreshIntervalMs;
            refreshTimer.Tick += OnRefreshTimerTick;
            refreshTimer.Start();

            SystemEvents.SessionEnding += OnSessionEnding;
            RefreshStatus();
        }

        /// <summary>
        /// 构建右键菜单
        /// </summary>
        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            // 界面字体与托盘菜单字号
            menu.Font = new Font(AppConstants.UiFontName, AppConstants.MenuFontSize);
            menu.Opening += OnMenuOpening;
            // 鼠标悬停在接管方式上时显示覆盖范围说明
            menu.ShowItemToolTips = true;

            statusItem = new ToolStripMenuItem("状态：启动中");
            statusItem.Enabled = false;
            pacStatusItem = new ToolStripMenuItem("Claude：读取中");
            pacStatusItem.Enabled = false;
            windowsStatusItem = new ToolStripMenuItem("Windows：读取中");
            windowsStatusItem.Enabled = false;

            BuildTakeoverItems();

            ToolStripMenuItem pacMenu = BuildPacMenu();
            // 子菜单使用与主菜单相同的字体
            pacMenu.DropDown.Font = menu.Font;

            ToolStripMenuItem windowsMenu = new ToolStripMenuItem("Windows 代理设置");
            useScriptItem = new ToolStripMenuItem("使用设置脚本", null, OnUseScriptClick);
            autoDetectItem = new ToolStripMenuItem("自动检测设置", null, OnAutoDetectClick);
            ToolStripMenuItem editUrlItem = new ToolStripMenuItem("编辑脚本地址…", null, OnEditUrlClick);
            ToolStripMenuItem openSettingsItem = new ToolStripMenuItem("打开 Windows 代理设置页", null, OnOpenSettingsClick);
            autoEnableScriptItem = new ToolStripMenuItem("启动时自动打开“使用设置脚本”", null, OnAutoEnableScriptClick);
            windowsMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                useScriptItem,
                autoDetectItem,
                editUrlItem,
                new ToolStripSeparator(),
                autoEnableScriptItem,
                new ToolStripSeparator(),
                openSettingsItem
            });
            // 子菜单使用与主菜单相同的字体
            windowsMenu.DropDown.Font = menu.Font;

            claudeItem = new ToolStripMenuItem("启动 Claude", null, OnClaudeClick);

            ToolStripMenuItem openLogItem = new ToolStripMenuItem("打开日志", null, OnOpenLogClick);
            ToolStripMenuItem openConfigItem = new ToolStripMenuItem("打开配置文件", null, OnOpenConfigClick);
            autoStartItem = new ToolStripMenuItem("开机自启", null, OnAutoStartClick);
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出", null, OnExitClick);

            menu.Items.AddRange(new ToolStripItem[]
            {
                statusItem,
                pacStatusItem,
                windowsStatusItem,
                new ToolStripSeparator(),
                // 托管策略
                takeoverItems[TakeoverKind.Policy],
                // 桌面版代理策略
                takeoverItems[TakeoverKind.DesktopEgress],
                // Claude Code 用户设置
                takeoverItems[TakeoverKind.CliSettings],
                new ToolStripSeparator(),
                pacMenu,
                windowsMenu,
                new ToolStripSeparator(),
                claudeItem,
                new ToolStripSeparator(),
                openLogItem,
                openConfigItem,
                autoStartItem,
                exitItem
            });
            return menu;
        }

        /// <summary>
        /// 构建三种接管方式的菜单项（可同时勾选），鼠标悬停时显示覆盖范围说明
        /// </summary>
        private void BuildTakeoverItems()
        {
            // 托管策略
            AddTakeoverItem(TakeoverKind.Policy, "接管 Claude Code（托管策略：桌面版 Code 会话 + CLI）",
                "写入 HKCU\\SOFTWARE\\Policies\\ClaudeCode。桌面版 Code 会话、独立 CLI、IDE 插件都会读取，优先级最高，其他工具改不掉。开关后需重启 Claude 桌面版；新开的 CLI 立即生效。");
            // 桌面版代理策略
            AddTakeoverItem(TakeoverKind.DesktopEgress, "接管 Claude 桌面版全部流量（桌面版代理策略）",
                "写入 HKCU\\SOFTWARE\\Policies\\Claude 的 egressProxyUrl。聊天页、Cowork 和 Code 会话都走本地代理，不影响独立 CLI。桌面版只在启动时读取，开关后需重启桌面版；本程序没运行时桌面版会连不上。");
            // Claude Code 用户设置
            AddTakeoverItem(TakeoverKind.CliSettings, "接管 Claude Code CLI（写入用户设置 settings.json）",
                "在 settings.json 的 env 中写入代理变量，只影响独立 CLI 与 IDE 插件，新开的 CLI 立即生效。文件可能被其他工具改动；托管策略开启时 CLI 以托管策略为准。");
        }

        /// <summary>
        /// 创建一个接管方式的菜单项并登记
        /// </summary>
        private void AddTakeoverItem(TakeoverKind kind, string text, string toolTip)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text, null, (sender, e) => ToggleTakeover(kind));
            item.ToolTipText = toolTip;
            // 菜单项原始文字，刷新时在其后追加状态说明
            item.Tag = text;
            takeoverItems[kind] = item;
        }

        /// <summary>
        /// 构建“Claude 的 PAC 规则”子菜单：PAC 来源切换、脚本地址、本地缓存开关
        /// </summary>
        private ToolStripMenuItem BuildPacMenu()
        {
            ToolStripMenuItem pacMenu = new ToolStripMenuItem("Claude 的 PAC 规则");
            fixedSourceItem = new ToolStripMenuItem("固定脚本地址（不受 Windows 开关影响）", null, OnFixedSourceClick);
            windowsSourceItem = new ToolStripMenuItem("跟随 Windows 代理设置（与浏览器一致）", null, OnWindowsSourceClick);
            pacUrlInfoItem = new ToolStripMenuItem("地址：读取中");
            pacUrlInfoItem.Enabled = false;
            ToolStripMenuItem editUrlItem = new ToolStripMenuItem("编辑脚本地址…", null, OnEditClaudeUrlClick);
            pacCacheItem =new ToolStripMenuItem("脚本地址下载不到时使用本地缓存", null, OnPacCacheClick);
            pacCacheInfoItem = new ToolStripMenuItem("缓存：读取中");
            pacCacheInfoItem.Enabled = false;
            blockWhenPacFailsItem = new ToolStripMenuItem("PAC 走不通时阻止连接（不直连）", null, OnBlockWhenPacFailsClick);
            pacMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                fixedSourceItem,
                windowsSourceItem,
                new ToolStripSeparator(),
                pacUrlInfoItem,
                editUrlItem,
                new ToolStripSeparator(),
                pacCacheItem,
                pacCacheInfoItem,
                new ToolStripSeparator(),
                blockWhenPacFailsItem
            });
            return pacMenu;
        }

        /// <summary>
        /// 把 PAC 来源、固定脚本地址、缓存开关同步给路线判定器（配置变化后调用）
        /// </summary>
        private void PushPacOptions()
        {
            resolver.UpdatePacOptions(config.IsFixedPacSource(), config.ClaudePacUrl, config.PacCacheEnabled);
        }

        /// <summary>
        /// Claude 当前实际使用的脚本地址：固定地址模式为 Claude 专用的固定地址；
        /// 跟随 Windows 时为 Windows 打开了“使用设置脚本”时填写的地址；没有时返回 null
        /// </summary>
        private string GetActivePacUrl(SystemProxyConfig windows)
        {
            if (config.IsFixedPacSource())
            {
                return config.ClaudePacUrl;
            }
            if (windows.UseScript && !string.IsNullOrWhiteSpace(windows.ScriptUrl))
            {
                return windows.ScriptUrl;
            }
            return null;
        }

        /// <summary>
        /// 地址记录为空时（首次运行或从旧版本升级），把 Windows 当前的脚本地址记下来
        /// </summary>
        private void SeedPacUrlHistory()
        {
            if (config.GetLatestPacUrl() != null)
            {
                return;
            }
            string windowsUrl = resolver.GetCurrentConfig().ScriptUrl;
            if (string.IsNullOrWhiteSpace(windowsUrl))
            {
                return;
            }
            config.RememberPacUrl(windowsUrl);
            AppConfigStore.Save(config);
            AppLogger.Info("已把 Windows 当前的脚本地址加入地址记录：" + windowsUrl);
        }

        /// <summary>
        /// Claude 还没有专用地址时（首次运行或从旧版本升级），用地址记录中最近一次使用的地址填上，
        /// 与升级前固定地址模式实际使用的地址一致
        /// </summary>
        private void SeedClaudePacUrl()
        {
            if (config.ClaudePacUrl != null)
            {
                return;
            }
            string latest = config.GetLatestPacUrl();
            if (latest == null)
            {
                return;
            }
            config.ClaudePacUrl = latest;
            AppConfigStore.Save(config);
            AppLogger.Info("已设置 Claude 的固定脚本地址：" + latest);
        }

        /// <summary>
        /// 打开“使用设置脚本”时要用的地址：优先用 Windows 中已填写的地址，否则用最近一次使用的地址；都没有时返回 null
        /// </summary>
        private string ResolveScriptUrl(SystemProxyConfig windows)
        {
            if (!string.IsNullOrWhiteSpace(windows.ScriptUrl))
            {
                return windows.ScriptUrl;
            }
            return config.GetLatestPacUrl();
        }

        /// <summary>
        /// 启动本地代理，并按配置恢复接管状态；代理启动失败时确保 Claude 不指向本地端口
        /// </summary>
        private void StartServerAndRestoreTakeover()
        {
            if (!server.Start(config.ListenPort))
            {
                DisableAllTakeovers();
                ShowBalloon("本地代理启动失败", "端口 " + config.ListenPort + " 无法监听：" + server.LastStartError, ToolTipIcon.Error, null);
                return;
            }
            if (!config.AnyTakeoverEnabled())
            {
                ShowBalloon(AppConstants.AppDisplayName + "已在托盘运行", "右键托盘图标，勾选一种“接管”方式后，Claude 会按 PAC 分流。", ToolTipIcon.Info, null);
                return;
            }
            // 按配置逐一恢复开启的接管方式
            foreach (ITakeoverMechanism mechanism in TakeoverMechanisms.All)
            {
                if (config.IsTakeoverEnabled(mechanism.Kind))
                {
                    TryEnableTakeover(mechanism.Kind);
                }
            }
        }

        /// <summary>
        /// 读取“是否兜底直连”配置
        /// </summary>
        private bool IsFallbackDirectEnabled()
        {
            return config.FallbackDirect;
        }

        /// <summary>
        /// 读取“PAC 走不通时阻止连接”配置
        /// </summary>
        private bool IsBlockWhenPacFailsEnabled()
        {
            return config.BlockWhenPacFails;
        }

        /// <summary>
        /// 打开菜单前刷新各项的勾选状态与文字
        /// </summary>
        private void OnMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            RefreshStatus();
            SystemProxyConfig windows = resolver.GetCurrentConfig();
            useScriptItem.Checked = windows.UseScript;
            autoDetectItem.Checked = windows.AutoDetect;
            autoEnableScriptItem.Checked = config.AutoEnableScriptOnStartup;
            RefreshPacMenu(windows);
            RefreshTakeoverItems();
            claudeItem.Text = ClaudeAppController.IsRunning() ? "重启 Claude" : "启动 Claude";
            autoStartItem.Checked = AutoStartManager.IsEnabled();
        }

        /// <summary>
        /// 刷新“Claude 的 PAC 规则”子菜单的勾选状态与说明文字
        /// </summary>
        private void RefreshPacMenu(SystemProxyConfig windows)
        {
            bool fixedSource = config.IsFixedPacSource();
            fixedSourceItem.Checked = fixedSource;
            windowsSourceItem.Checked = !fixedSource;
            pacCacheItem.Checked = config.PacCacheEnabled;
            blockWhenPacFailsItem.Checked = config.BlockWhenPacFails;
            string activeUrl = GetActivePacUrl(windows);
            if (activeUrl != null)
            {
                pacUrlInfoItem.Text = "地址：" + activeUrl;
            }
            else if (fixedSource)
            {
                pacUrlInfoItem.Text = "地址：未设置（点“编辑脚本地址…”填写）";
            }
            else
            {
                pacUrlInfoItem.Text = "地址：Windows 未打开“使用设置脚本”";
            }
            pacCacheInfoItem.Visible = config.PacCacheEnabled;
            DateTime? cachedAt = resolver.GetPacCacheTime(activeUrl);
            pacCacheInfoItem.Text = cachedAt.HasValue
                ? "缓存保存于 " + cachedAt.Value.ToString("yyyy-MM-dd HH:mm")
                : "缓存：暂无（在线 PAC 可用后自动保存）";
        }

        /// <summary>
        /// 点击“固定脚本地址”：PAC 来源切换为固定地址
        /// </summary>
        private void OnFixedSourceClick(object sender, EventArgs e)
        {
            // PAC 来源：固定地址
            ChangePacSource(AppConstants.PacSourceFixed);
        }

        /// <summary>
        /// 点击“跟随 Windows 代理设置”：PAC 来源切换为跟随 Windows
        /// </summary>
        private void OnWindowsSourceClick(object sender, EventArgs e)
        {
            // PAC 来源：跟随 Windows 代理设置
            ChangePacSource(AppConstants.PacSourceWindows);
        }

        /// <summary>
        /// 切换 PAC 来源并保存；已接管时 Claude 立即按新规则分流，无需重启
        /// </summary>
        private void ChangePacSource(string pacSource)
        {
            if (string.Equals(config.PacSource, pacSource, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            config.PacSource = pacSource;
            AppConfigStore.Save(config);
            PushPacOptions();
            string title;
            string text;
            if (config.IsFixedPacSource())
            {
                string fixedUrl = config.ClaudePacUrl;
                title = "Claude 改用固定脚本地址";
                text = fixedUrl != null
                    ? "地址：" + fixedUrl + "。Windows 的 PAC 开关不再影响 Claude。"
                    : "还没有脚本地址，Claude 的连接" + (config.BlockWhenPacFails ? "会被阻止" : "暂时直连") + "。请在“编辑脚本地址…”中填写。";
            }
            else
            {
                title = "Claude 改为跟随 Windows 代理设置";
                text = config.BlockWhenPacFails
                    ? "Windows 关掉“使用设置脚本”且没有手动代理时，Claude 的连接会被阻止（不直连）。"
                    : "与浏览器一致：Windows 关掉“使用设置脚本”后，Claude 也会直连。";
            }
            ShowBalloon(title, text, ToolTipIcon.Info, null);
            RefreshStatus();
        }

        /// <summary>
        /// 点击“脚本地址下载不到时使用本地缓存”：切换并保存
        /// </summary>
        private void OnPacCacheClick(object sender, EventArgs e)
        {
            config.PacCacheEnabled = !config.PacCacheEnabled;
            AppConfigStore.Save(config);
            PushPacOptions();
            RefreshStatus();
        }

        /// <summary>
        /// 点击“PAC 走不通时阻止连接（不直连）”：切换并保存，立即对新请求生效
        /// </summary>
        private void OnBlockWhenPacFailsClick(object sender, EventArgs e)
        {
            config.BlockWhenPacFails = !config.BlockWhenPacFails;
            AppConfigStore.Save(config);
            AppLogger.Info("PAC 走不通时阻止连接：" + (config.BlockWhenPacFails ? "开启" : "关闭"));
            string text = config.BlockWhenPacFails
                ? "PAC 拿不到或 PAC 给出的代理都连不上时，Claude 的连接会被阻止，不再直连。"
                : "PAC 走不通时恢复为直连。";
            ShowBalloon(config.BlockWhenPacFails ? "已开启：PAC 走不通时阻止连接" : "已关闭：PAC 走不通时阻止连接", text, ToolTipIcon.Info, null);
            RefreshStatus();
        }

        /// <summary>
        /// 左键单击托盘图标时也弹出菜单
        /// </summary>
        private void OnNotifyIconMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            try
            {
                // NotifyIcon 没有公开“显示菜单”的方法，通过反射调用内部方法
                MethodInfo method = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
                if (method != null)
                {
                    method.Invoke(notifyIcon, null);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("左键弹出菜单失败", ex);
            }
        }

        /// <summary>
        /// 定时刷新状态
        /// </summary>
        private void OnRefreshTimerTick(object sender, EventArgs e)
        {
            RefreshStatus();
            ShowDueBlockAlert();
        }

        /// <summary>
        /// 有到期的阻止提醒时显示通知（频率由 BlockMonitor 控制），点击通知打开日志
        /// </summary>
        private void ShowDueBlockAlert()
        {
            string title;
            string text;
            if (!blockMonitor.TryTakeAlert(out title, out text))
            {
                return;
            }
            ShowBalloon(title, text, ToolTipIcon.Warning, OpenTodayLog);
        }

        /// <summary>
        /// 刷新托盘图标、提示文字和状态行
        /// </summary>
        private void RefreshStatus()
        {
            EnsureScriptDuringStartup();
            bool running = server.IsRunning;
            List<string> activeNames = DetectTakeoverStates(running);
            bool active = running && activeNames.Count > 0;
            string takeoverText = "已接管（" + string.Join("、", activeNames) + "）";
            // 判断上游“最近失败”的时间窗口
            bool warning = resolver.PacRecentlyFailed || stats.HasRecentFailure(AppConstants.UpstreamHealthWindowSeconds);
            // 判断“最近有连接被阻止”的时间窗口
            bool blocking = blockMonitor.HasRecentBlock(AppConstants.BlockRecentWindowSeconds);
            Icon icon;
            string stateText;
            if (!running)
            {
                icon = iconError;
                stateText = "本地代理未运行";
            }
            else if (active && blocking)
            {
                icon = iconError;
                stateText = takeoverText + " · 正在阻止连接，见日志";
            }
            else if (active && warning)
            {
                icon = iconWarning;
                stateText = takeoverText + " · 有异常，见日志";
            }
            else if (active)
            {
                icon = iconActive;
                stateText = takeoverText;
            }
            else
            {
                icon = iconInactive;
                stateText = "未接管 Claude";
            }
            if (!ReferenceEquals(icon, currentIcon))
            {
                notifyIcon.Icon = icon;
                currentIcon = icon;
            }
            notifyIcon.Text = Truncate(AppConstants.AppDisplayName + "：" + stateText + "\n累计连接 " + stats.TotalConnections, AppConstants.TrayTextMaxLength);
            long blocked = blockMonitor.TotalBlocked;
            statusItem.Text = "状态：" + stateText + " · 端口 " + config.ListenPort + " · 连接 " + stats.TotalConnections + "（失败 " + stats.FailedConnections
                + (blocked > 0 ? "，阻止 " + blocked : "") + "）";
            pacStatusItem.Text = BuildPacStatusText();
            windowsStatusItem.Text = BuildWindowsStatusText();
        }

        /// <summary>
        /// 生成 Claude 分流规则的状态描述
        /// </summary>
        private string BuildPacStatusText()
        {
            string text = "Claude：" + (config.IsFixedPacSource() ? "固定脚本地址" : "跟随 Windows") + " · 本地缓存 " + (config.PacCacheEnabled ? "开" : "关")
                + " · 走不通时" + (config.BlockWhenPacFails ? "阻止" : "直连");
            if (resolver.PacRecentlyFailed)
            {
                text += " · PAC 下载失败";
            }
            else if (resolver.PacCacheRecentlyUsed)
            {
                text += " · 在线 PAC 不可用，正在用缓存";
            }
            return text;
        }

        /// <summary>
        /// 启动保障：开启“启动时自动打开使用设置脚本”后，在启动后的一段时间内发现它是关的就打开。
        /// 开机时其他程序（例如 v2rayN 的“清除系统代理”模式）可能在本程序之后才清除系统代理，因此不只检查一次。
        /// </summary>
        private void EnsureScriptDuringStartup()
        {
            if (!config.AutoEnableScriptOnStartup || startupScriptEnforcementEnded)
            {
                return;
            }
            // 启动保障时长
            if ((DateTime.Now - startedAt).TotalSeconds > AppConstants.StartupScriptEnforceSeconds)
            {
                startupScriptEnforcementEnded = true;
                return;
            }
            SystemProxyConfig windows = resolver.GetCurrentConfig();
            if (windows.UseScript)
            {
                return;
            }
            // 启动保障期内最多自动打开的次数
            if (startupScriptApplyCount >= AppConstants.StartupScriptMaxApplies)
            {
                startupScriptEnforcementEnded = true;
                AppLogger.Warn("“使用设置脚本”在启动后被反复关闭，已达到自动打开次数上限，不再尝试。请检查是否有其他程序在清除系统代理（例如 v2rayN 的“清除系统代理”模式）");
                return;
            }
            string url = ResolveScriptUrl(windows);
            if (string.IsNullOrWhiteSpace(url))
            {
                // 没有任何可用的地址，打开开关也没有意义，结束启动保障
                startupScriptEnforcementEnded = true;
                AppLogger.Warn("启动时要自动打开“使用设置脚本”，但 Windows 和地址记录中都没有脚本地址，已跳过");
                return;
            }
            startupScriptApplyCount++;
            try
            {
                SystemProxySettings.SetUseScript(true, url);
            }
            catch (Exception ex)
            {
                AppLogger.Error("启动时自动打开“使用设置脚本”失败", ex);
                return;
            }
            resolver.Invalidate();
            if (startupScriptApplyCount == 1)
            {
                AppLogger.Info("启动时自动打开了“使用设置脚本”");
                ShowBalloon("已自动打开“使用设置脚本”", "按“启动时自动打开”的设置，已打开 Windows 的 PAC。", ToolTipIcon.Info, null);
            }
            else
            {
                AppLogger.Warn("“使用设置脚本”在启动后被其他程序关闭，已第 " + startupScriptApplyCount + " 次重新打开");
            }
        }

        /// <summary>
        /// 读取三种接管方式的当前状态，返回已生效的方式名称；同时检查是否有接管值被其他程序改掉
        /// </summary>
        private List<string> DetectTakeoverStates(bool running)
        {
            List<string> activeNames = new List<string>();
            foreach (ITakeoverMechanism mechanism in TakeoverMechanisms.All)
            {
                bool active = running && IsTakeoverActive(mechanism.Kind);
                DetectExternalTakeoverChange(mechanism, running, active);
                if (active)
                {
                    activeNames.Add(mechanism.ShortName);
                }
            }
            return activeNames;
        }

        /// <summary>
        /// 发现某种接管方式的值被其他程序改掉时，只记录日志并提示，不自动写回（用于观察原因；可在菜单中重新勾选恢复）
        /// </summary>
        private void DetectExternalTakeoverChange(ITakeoverMechanism mechanism, bool running, bool active)
        {
            bool lastSeen;
            lastSeenTakeoverActive.TryGetValue(mechanism.Kind, out lastSeen);
            bool unexpectedlyLost = lastSeen && !active && running
                && config.IsTakeoverEnabled(mechanism.Kind) && !takeoverSuspendedBySelf;
            lastSeenTakeoverActive[mechanism.Kind] = active;
            if (!unexpectedlyLost)
            {
                return;
            }
            string currentValue;
            try
            {
                currentValue = mechanism.DescribeCurrentValue();
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取接管设置失败：" + mechanism.ShortName, ex);
                currentValue = "（读取失败）";
            }
            AppLogger.Warn("检测到接管值被其他程序修改（" + mechanism.ShortName + "，本程序未做任何写入），当前值：" + currentValue);
            ShowBalloon("接管被其他程序改掉了（" + mechanism.ShortName + "）", "详情已记入日志。在菜单中点击该项可重新写入。", ToolTipIcon.Warning, null);
        }

        /// <summary>
        /// 打开菜单前刷新三种接管方式的勾选状态：勾选表示当前确实生效；配置开启但值被改掉时追加“已被改动，点击恢复”
        /// </summary>
        private void RefreshTakeoverItems()
        {
            bool policyActive = server.IsRunning && IsTakeoverActive(TakeoverKind.Policy);
            foreach (ITakeoverMechanism mechanism in TakeoverMechanisms.All)
            {
                ToolStripMenuItem item = takeoverItems[mechanism.Kind];
                bool active = server.IsRunning && IsTakeoverActive(mechanism.Kind);
                item.Enabled = server.IsRunning;
                item.Checked = active;
                string suffix = string.Empty;
                if (!active && config.IsTakeoverEnabled(mechanism.Kind))
                {
                    suffix = "  ·  已被改动，点击恢复";
                }
                else if (active && mechanism.Kind == TakeoverKind.CliSettings && policyActive)
                {
                    // 托管策略优先级更高，CLI 实际按托管策略走
                    suffix = "  ·  托管策略开启时以其为准";
                }
                else if (active && mechanism.Kind == TakeoverKind.DesktopEgress && DesktopEgressTakeover.MachinePolicyPresent())
                {
                    suffix = "  ·  机器级策略存在，不生效";
                }
                item.Text = item.Tag + suffix;
            }
        }

        /// <summary>
        /// 生成 Windows 代理设置的状态描述
        /// </summary>
        private string BuildWindowsStatusText()
        {
            SystemProxyConfig windows = resolver.GetCurrentConfig();
            string text = "Windows：设置脚本 " + (windows.UseScript ? "开" : "关") + " · 自动检测 " + (windows.AutoDetect ? "开" : "关");
            if (windows.UseManualProxy)
            {
                text += " · 手动代理 开";
            }
            return text;
        }

        /// <summary>
        /// 截断文字到指定长度
        /// </summary>
        private static string Truncate(string text, int maxLength)
        {
            if (text.Length <= maxLength)
            {
                return text;
            }
            return text.Substring(0, maxLength);
        }

        /// <summary>
        /// 判断某种接管方式当前是否生效（读取失败时视为未生效）
        /// </summary>
        private bool IsTakeoverActive(TakeoverKind kind)
        {
            ITakeoverMechanism mechanism = TakeoverMechanisms.Get(kind);
            try
            {
                return mechanism.IsActive(config.ListenPort);
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取接管状态失败：" + mechanism.ShortName, ex);
                return false;
            }
        }

        /// <summary>
        /// 桌面版 Code 会话是否被接管（托管策略或桌面版代理策略任一生效）
        /// </summary>
        private bool IsDesktopTakenOver()
        {
            // 托管策略、桌面版代理策略
            return IsTakeoverActive(TakeoverKind.Policy) || IsTakeoverActive(TakeoverKind.DesktopEgress);
        }

        /// <summary>
        /// 开启某种接管方式，失败时提示
        /// </summary>
        private bool TryEnableTakeover(TakeoverKind kind)
        {
            ITakeoverMechanism mechanism = TakeoverMechanisms.Get(kind);
            try
            {
                mechanism.Enable(config.ListenPort, config.NoProxy);
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error("接管失败：" + mechanism.ShortName, ex);
                ShowBalloon("接管失败（" + mechanism.ShortName + "）", ex.Message, ToolTipIcon.Error, null);
                return false;
            }
        }

        /// <summary>
        /// 撤销某种接管方式，失败时提示
        /// </summary>
        private bool TryDisableTakeover(TakeoverKind kind)
        {
            ITakeoverMechanism mechanism = TakeoverMechanisms.Get(kind);
            try
            {
                mechanism.Disable(config.ListenPort);
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error("取消接管失败：" + mechanism.ShortName, ex);
                ShowBalloon("取消接管失败（" + mechanism.ShortName + "）", ex.Message, ToolTipIcon.Error, null);
                return false;
            }
        }

        /// <summary>
        /// 撤销全部接管方式（配置中的选择保留，下次启动时恢复）
        /// </summary>
        private void DisableAllTakeovers()
        {
            foreach (ITakeoverMechanism mechanism in TakeoverMechanisms.All)
            {
                TryDisableTakeover(mechanism.Kind);
            }
        }

        /// <summary>
        /// 点击某个接管方式：已生效则撤销，未生效（含被其他程序改掉）则写入，并记住选择
        /// </summary>
        private void ToggleTakeover(TakeoverKind kind)
        {
            if (IsTakeoverActive(kind))
            {
                if (TryDisableTakeover(kind))
                {
                    config.SetTakeoverEnabled(kind, false);
                    AppConfigStore.Save(config);
                    NotifyTakeoverChanged(kind, false);
                }
            }
            else
            {
                if (!server.IsRunning)
                {
                    ShowBalloon("无法接管 Claude", "本地代理没有运行。", ToolTipIcon.Warning, null);
                    return;
                }
                if (TryEnableTakeover(kind))
                {
                    config.SetTakeoverEnabled(kind, true);
                    AppConfigStore.Save(config);
                    NotifyTakeoverChanged(kind, true);
                }
            }
            RefreshStatus();
        }

        /// <summary>
        /// 开关接管方式后的提示：说明影响范围、是否需要重启，以及与其他方式的覆盖关系
        /// </summary>
        private void NotifyTakeoverChanged(TakeoverKind kind, bool enabled)
        {
            bool policyActive = IsTakeoverActive(TakeoverKind.Policy);
            switch (kind)
            {
                // 托管策略
                case TakeoverKind.Policy:
                    ShowBalloon(enabled ? "已接管 Claude Code（托管策略）" : "已取消托管策略接管",
                        (enabled ? "桌面版 Code 会话、CLI、IDE 插件会按 PAC 分流。" : "Claude Code 恢复默认的网络行为（其他已开启的接管方式仍然有效）。")
                        + "新开的 CLI 立即生效；桌面版需要重启，点击此提示重启 Claude。",
                        ToolTipIcon.Info, RestartClaudeWithConfirm);
                    break;
                // 桌面版代理策略
                case TakeoverKind.DesktopEgress:
                    ShowBalloon(enabled ? "已接管 Claude 桌面版全部流量" : "已取消桌面版代理策略",
                        (enabled
                            ? "重启桌面版后，聊天页、Cowork 和 Code 会话都走本地代理（本程序退出时会撤销）。" + (policyActive ? "Code 会话的代理仍以托管策略为准。" : string.Empty)
                            : "重启桌面版后恢复为系统代理设置。")
                        + "点击此提示重启 Claude。",
                        ToolTipIcon.Info, RestartClaudeWithConfirm);
                    break;
                // Claude Code 用户设置
                case TakeoverKind.CliSettings:
                    ShowBalloon(enabled ? "已接管 Claude Code CLI（用户设置）" : "已取消用户设置接管",
                        enabled
                            ? "已写入 " + AppConstants.CliSettingsFilePath + "，新开的 CLI 立即生效。" + (policyActive ? "托管策略开启期间，CLI 以托管策略为准。" : string.Empty)
                            : "已还原 " + AppConstants.CliSettingsFilePath + " 中的代理变量，新开的 CLI 立即生效。",
                        ToolTipIcon.Info, null);
                    break;
            }
        }

        /// <summary>
        /// 点击“使用设置脚本”：切换 Windows 的 PAC 开关
        /// </summary>
        private void OnUseScriptClick(object sender, EventArgs e)
        {
            // 用户手动开关后，以用户的操作为准，结束启动保障
            startupScriptEnforcementEnded = true;
            SystemProxyConfig current = resolver.GetCurrentConfig();
            bool target = !current.UseScript;
            string url = ResolveScriptUrl(current);
            if (target && string.IsNullOrWhiteSpace(url))
            {
                // 还没有任何地址：先让用户填写，保存后再打开（入口：打开“使用设置脚本”前补填地址）
                ShowPacUrlDialog(PacUrlDialogEntry.EnableWindowsScript);
                return;
            }
            try
            {
                SystemProxySettings.SetUseScript(target, url);
            }
            catch (Exception ex)
            {
                AppLogger.Error("修改“使用设置脚本”失败", ex);
                ShowBalloon("修改失败", ex.Message, ToolTipIcon.Error, null);
                return;
            }
            resolver.Invalidate();
            NotifyWindowsSettingChanged("使用设置脚本" + (target ? "已打开" : "已关闭"));
        }

        /// <summary>
        /// 点击“自动检测设置”：切换 Windows 的 WPAD 开关
        /// </summary>
        private void OnAutoDetectClick(object sender, EventArgs e)
        {
            SystemProxyConfig current = resolver.GetCurrentConfig();
            bool target = !current.AutoDetect;
            try
            {
                SystemProxySettings.SetAutoDetect(target);
            }
            catch (Exception ex)
            {
                AppLogger.Error("修改“自动检测设置”失败", ex);
                ShowBalloon("修改失败", ex.Message, ToolTipIcon.Error, null);
                return;
            }
            resolver.Invalidate();
            NotifyWindowsSettingChanged("自动检测设置" + (target ? "已打开" : "已关闭"));
        }

        /// <summary>
        /// 点击“启动时自动打开使用设置脚本”：切换并保存配置；开启时若 PAC 当前是关的，立即打开
        /// </summary>
        private void OnAutoEnableScriptClick(object sender, EventArgs e)
        {
            config.AutoEnableScriptOnStartup = !config.AutoEnableScriptOnStartup;
            AppConfigStore.Save(config);
            AppLogger.Info(config.AutoEnableScriptOnStartup ? "已开启：启动时自动打开“使用设置脚本”" : "已关闭：启动时自动打开“使用设置脚本”");
            SystemProxyConfig current = resolver.GetCurrentConfig();
            if (!config.AutoEnableScriptOnStartup || current.UseScript)
            {
                return;
            }
            string url = ResolveScriptUrl(current);
            if (string.IsNullOrWhiteSpace(url))
            {
                // 还没有任何地址：先让用户填写，保存后再打开（入口：打开“使用设置脚本”前补填地址）
                ShowPacUrlDialog(PacUrlDialogEntry.EnableWindowsScript);
                return;
            }
            try
            {
                SystemProxySettings.SetUseScript(true, url);
            }
            catch (Exception ex)
            {
                AppLogger.Error("打开“使用设置脚本”失败", ex);
                ShowBalloon("修改失败", ex.Message, ToolTipIcon.Error, null);
                return;
            }
            resolver.Invalidate();
            NotifyWindowsSettingChanged("使用设置脚本已打开");
        }

        /// <summary>
        /// 点击“Windows 代理设置 → 编辑脚本地址”：默认只保存到 Windows
        /// </summary>
        private void OnEditUrlClick(object sender, EventArgs e)
        {
            // 入口：从“Windows 代理设置”菜单进入
            ShowPacUrlDialog(PacUrlDialogEntry.Windows);
        }

        /// <summary>
        /// 点击“Claude 的 PAC 规则 → 编辑脚本地址”：默认只保存到 Claude
        /// </summary>
        private void OnEditClaudeUrlClick(object sender, EventArgs e)
        {
            // 入口：从“Claude 的 PAC 规则”菜单进入
            ShowPacUrlDialog(PacUrlDialogEntry.Claude);
        }

        /// <summary>
        /// 弹出编辑脚本地址窗口：按勾选保存到 Claude 和/或 Windows，并记入地址记录；窗口中删除的记录无论保存与否都生效
        /// </summary>
        /// <param name="entry">打开窗口的入口，决定默认勾选</param>
        private void ShowPacUrlDialog(PacUrlDialogEntry entry)
        {
            SystemProxyConfig current = resolver.GetCurrentConfig();
            DialogResult result;
            string pacUrl;
            bool saveToClaude;
            bool saveToWindows;
            IList<string> removedUrls;
            using (PacUrlDialog dialog = new PacUrlDialog(BuildPacUrlDialogOptions(entry, current)))
            {
                result = dialog.ShowDialog();
                pacUrl = dialog.PacUrl;
                saveToClaude = dialog.SaveToClaude;
                saveToWindows = dialog.SaveToWindows;
                removedUrls = dialog.RemovedUrls;
            }
            bool configChanged = false;
            foreach (string removed in removedUrls)
            {
                configChanged |= config.ForgetPacUrl(removed);
            }
            if (result == DialogResult.OK)
            {
                config.RememberPacUrl(pacUrl);
                if (saveToClaude)
                {
                    config.ClaudePacUrl = pacUrl;
                }
                configChanged = true;
            }
            if (configChanged)
            {
                AppConfigStore.Save(config);
            }
            if (result != DialogResult.OK)
            {
                return;
            }
            if (saveToClaude)
            {
                PushPacOptions();
            }
            // 入口为打开“使用设置脚本”前补填地址时，写入 Windows 的同时打开“使用设置脚本”
            bool enableScript = entry == PacUrlDialogEntry.EnableWindowsScript;
            if (saveToWindows && !TrySaveWindowsScriptUrl(pacUrl, enableScript))
            {
                return;
            }
            NotifyPacUrlSaved(saveToClaude, saveToWindows, enableScript);
        }

        /// <summary>
        /// 生成编辑窗口的打开参数：按入口决定预填地址与默认勾选，并带上两边的当前地址
        /// </summary>
        private PacUrlDialogOptions BuildPacUrlDialogOptions(PacUrlDialogEntry entry, SystemProxyConfig current)
        {
            // 入口：从“Claude 的 PAC 规则”菜单进入
            bool fromClaude = entry == PacUrlDialogEntry.Claude;
            PacUrlDialogOptions options = new PacUrlDialogOptions();
            // 从 Claude 入口进入时预填 Claude 的地址，其他入口预填 Windows 的地址
            options.InitialUrl = fromClaude && config.ClaudePacUrl != null ? config.ClaudePacUrl : ResolveScriptUrl(current);
            options.History = config.PacUrlHistory;
            options.Hint = BuildPacUrlDialogHint(entry, current.UseScript);
            options.ClaudeCurrentUrl = config.ClaudePacUrl;
            options.ClaudeFollowsWindows = !config.IsFixedPacSource();
            options.SaveToClaude = fromClaude;
            options.WindowsCurrentUrl = string.IsNullOrWhiteSpace(current.ScriptUrl) ? null : current.ScriptUrl;
            options.SaveToWindows = !fromClaude;
            // 入口：打开“使用设置脚本”前补填地址，此时必须保存到 Windows
            options.WindowsRequired = entry == PacUrlDialogEntry.EnableWindowsScript;
            return options;
        }

        /// <summary>
        /// 编辑脚本地址窗口打开时的提示文字
        /// </summary>
        private static string BuildPacUrlDialogHint(PacUrlDialogEntry entry, bool scriptEnabled)
        {
            // 入口：打开“使用设置脚本”前补填地址
            if (entry == PacUrlDialogEntry.EnableWindowsScript)
            {
                return "Windows 还没有脚本地址。填写并保存后，会同时打开“使用设置脚本”。";
            }
            // 入口：从“Windows 代理设置”菜单进入
            if (entry == PacUrlDialogEntry.Windows && !scriptEnabled)
            {
                return "提示：Windows 的“使用设置脚本”目前是关闭的，保存地址不会自动打开它。";
            }
            return string.Empty;
        }

        /// <summary>
        /// 把脚本地址写入 Windows（可同时打开“使用设置脚本”），失败时提示并返回 false
        /// </summary>
        private bool TrySaveWindowsScriptUrl(string pacUrl, bool enableScript)
        {
            try
            {
                if (enableScript)
                {
                    SystemProxySettings.EnableScriptWithUrl(pacUrl);
                }
                else
                {
                    SystemProxySettings.SetScriptUrl(pacUrl);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("写入 Windows 脚本地址失败", ex);
                ShowBalloon("写入 Windows 失败", ex.Message, ToolTipIcon.Error, null);
                return false;
            }
            resolver.Invalidate();
            return true;
        }

        /// <summary>
        /// 保存脚本地址后的提示：说明写到了哪里，以及 Claude 是否随之生效
        /// </summary>
        private void NotifyPacUrlSaved(bool saveToClaude, bool saveToWindows, bool scriptEnabled)
        {
            bool fixedSource = config.IsFixedPacSource();
            List<string> parts = new List<string>();
            if (saveToClaude)
            {
                parts.Add(fixedSource ? "Claude 已改用新地址" : "Claude 的地址已保存，切换到“固定脚本地址”后使用");
            }
            if (saveToWindows)
            {
                parts.Add(scriptEnabled ? "Windows 已写入并打开“使用设置脚本”" : "Windows 已写入");
            }
            bool takeover = IsDesktopTakenOver();
            Action action = null;
            if (saveToWindows && !takeover)
            {
                parts.Add("Claude 当前未被接管，可能需要重启 Claude 才会跟随（点击此提示重启）");
                action = RestartClaudeWithConfirm;
            }
            else if (saveToWindows && !fixedSource)
            {
                parts.Add("Claude 跟随 Windows，已同时生效");
            }
            else if (saveToWindows && !saveToClaude)
            {
                parts.Add("Claude 使用自己的固定地址，不受影响");
            }
            ShowBalloon("脚本地址已保存", string.Join("；", parts) + "。", ToolTipIcon.Info, action);
            RefreshStatus();
        }

        /// <summary>
        /// Windows 代理设置修改后的提示：已接管时 Claude 立即跟随；未接管时可能需要重启 Claude
        /// </summary>
        private void NotifyWindowsSettingChanged(string title)
        {
            bool takeover = IsDesktopTakenOver();
            if (takeover && config.IsFixedPacSource())
            {
                string fixedUrl = config.ClaudePacUrl;
                ShowBalloon(title, "Windows 已生效。Claude 使用固定脚本地址（" + (fixedUrl ?? "未设置") + "），不受 Windows 开关影响。", ToolTipIcon.Info, null);
            }
            else if (takeover)
            {
                ShowBalloon(title, "Windows 和 Claude 已同时生效。", ToolTipIcon.Info, null);
            }
            else
            {
                ShowBalloon(title, "Windows 已生效。Claude 当前未被接管，可能需要重启 Claude 才会跟随（点击此提示重启）。", ToolTipIcon.Info, RestartClaudeWithConfirm);
            }
            RefreshStatus();
        }

        /// <summary>
        /// 点击“打开 Windows 代理设置页”
        /// </summary>
        private void OnOpenSettingsClick(object sender, EventArgs e)
        {
            // Windows 代理设置页地址
            OpenWithShell(AppConstants.WindowsProxySettingsUri);
        }

        /// <summary>
        /// 点击“启动 Claude / 重启 Claude”
        /// </summary>
        private void OnClaudeClick(object sender, EventArgs e)
        {
            if (ClaudeAppController.IsRunning())
            {
                RestartClaudeWithConfirm();
                return;
            }
            try
            {
                ClaudeAppController.Start(config.ClaudeAppId);
            }
            catch (Exception ex)
            {
                AppLogger.Error("启动 Claude 失败", ex);
                ShowBalloon("启动 Claude 失败", ex.Message, ToolTipIcon.Error, null);
            }
        }

        /// <summary>
        /// 确认后重启 Claude（在后台线程执行，完成后提示结果）
        /// </summary>
        private void RestartClaudeWithConfirm()
        {
            if (!ClaudeAppController.IsRunning())
            {
                OnClaudeClick(this, EventArgs.Empty);
                return;
            }
            DialogResult answer = ShowTopMostMessage("重启会关闭 Claude，并中断其中正在运行的会话。\n\n确定要重启 Claude 吗？", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                return;
            }
            string appId = config.ClaudeAppId;
            Task<string> restartTask = Task.Run(() => ClaudeAppController.Restart(appId));
            restartTask.ContinueWith(OnRestartFinished, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>
        /// 重启 Claude 完成后的提示（在界面线程执行）
        /// </summary>
        private void OnRestartFinished(Task<string> task)
        {
            if (task.IsFaulted)
            {
                AppLogger.Error("重启 Claude 失败", task.Exception);
                ShowBalloon("重启 Claude 失败", task.Exception.GetBaseException().Message, ToolTipIcon.Error, null);
                return;
            }
            if (task.Result != null)
            {
                ShowBalloon("重启 Claude 失败", task.Result, ToolTipIcon.Error, null);
                return;
            }
            ShowBalloon("已重启 Claude", "Claude 正在启动。", ToolTipIcon.Info, null);
        }

        /// <summary>
        /// 点击“打开日志”：打开今天的日志文件，不存在时打开日志目录
        /// </summary>
        private void OnOpenLogClick(object sender, EventArgs e)
        {
            OpenTodayLog();
        }

        /// <summary>
        /// 打开今天的日志文件，不存在时打开日志目录（菜单“打开日志”与阻止提醒共用）
        /// </summary>
        private void OpenTodayLog()
        {
            string todayLog = AppLogger.TodayLogFilePath();
            if (File.Exists(todayLog))
            {
                OpenWithShell(todayLog);
                return;
            }
            Directory.CreateDirectory(AppConstants.LogDirectory);
            OpenWithShell(AppConstants.LogDirectory);
        }

        /// <summary>
        /// 点击“打开配置文件”（修改端口等配置后需要重启本程序）
        /// </summary>
        private void OnOpenConfigClick(object sender, EventArgs e)
        {
            AppConfigStore.Save(config);
            OpenWithShell("notepad.exe", AppConstants.ConfigFilePath);
        }

        /// <summary>
        /// 点击“开机自启”
        /// </summary>
        private void OnAutoStartClick(object sender, EventArgs e)
        {
            try
            {
                AutoStartManager.SetEnabled(!AutoStartManager.IsEnabled());
            }
            catch (Exception ex)
            {
                AppLogger.Error("修改开机自启失败", ex);
                ShowBalloon("修改开机自启失败", ex.Message, ToolTipIcon.Error, null);
            }
        }

        /// <summary>
        /// 点击“退出”：撤销对 Claude 的接管后退出（配置中的接管选择保留，下次启动自动恢复）
        /// </summary>
        private void OnExitClick(object sender, EventArgs e)
        {
            AppLogger.Info("用户退出程序");
            refreshTimer.Stop();
            DisableAllTakeovers();
            server.Stop();
            resolver.Dispose();
            SystemEvents.SessionEnding -= OnSessionEnding;
            notifyIcon.Visible = false;
            notifyIcon.Dispose();
            ExitThread();
        }

        /// <summary>
        /// 注销或关机时：开启了开机自启则保留接管（登录后本程序会自动启动，Claude 一启动就是接管状态）；
        /// 否则撤销接管，避免下次登录时 Claude 指向一个没有程序在监听的本地端口
        /// </summary>
        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            bool autoStart;
            try
            {
                autoStart = AutoStartManager.IsEnabled();
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取开机自启状态失败，按未开启处理", ex);
                autoStart = false;
            }
            if (autoStart)
            {
                AppLogger.Info("系统即将注销或关机：已开启开机自启，保留对 Claude 的接管");
                return;
            }
            AppLogger.Info("系统即将注销或关机：未开启开机自启，撤销对 Claude 的接管");
            takeoverSuspendedBySelf = true;
            DisableAllTakeovers();
        }

        /// <summary>
        /// 点击气泡通知：执行附带的操作
        /// </summary>
        private void OnBalloonTipClicked(object sender, EventArgs e)
        {
            Action action = pendingBalloonAction;
            pendingBalloonAction = null;
            if (action != null)
            {
                action();
            }
        }

        /// <summary>
        /// 显示气泡通知；action 不为空时，点击通知会执行它
        /// </summary>
        private void ShowBalloon(string title, string text, ToolTipIcon icon, Action action)
        {
            pendingBalloonAction = action;
            // 气泡通知的显示时长
            notifyIcon.ShowBalloonTip(AppConstants.BalloonTimeoutMs, title, text, icon);
        }

        /// <summary>
        /// 显示置顶的消息框（托盘程序没有主窗口，需要临时窗口作为所有者才能置顶）
        /// </summary>
        private static DialogResult ShowTopMostMessage(string text, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            using (Form owner = new Form())
            {
                owner.TopMost = true;
                owner.ShowInTaskbar = false;
                owner.StartPosition = FormStartPosition.Manual;
                owner.Location = new Point(-2000, -2000);
                owner.Size = new Size(1, 1);
                owner.Show();
                owner.Activate();
                // 程序显示名称
                return MessageBox.Show(owner, text, AppConstants.AppDisplayName, buttons, icon);
            }
        }

        /// <summary>
        /// 用系统默认方式打开文件、目录或地址
        /// </summary>
        private void OpenWithShell(string target)
        {
            OpenWithShell(target, null);
        }

        /// <summary>
        /// 用系统默认方式打开（可带参数）
        /// </summary>
        private void OpenWithShell(string fileName, string arguments)
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo(fileName);
                startInfo.UseShellExecute = true;
                if (arguments != null)
                {
                    startInfo.Arguments = "\"" + arguments + "\"";
                }
                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                AppLogger.Error("打开失败：" + fileName, ex);
                ShowBalloon("打开失败", ex.Message, ToolTipIcon.Error, null);
            }
        }
    }
}
