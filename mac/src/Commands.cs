using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 各个子命令的实现（命令行与交互菜单共用），返回值为进程退出码。
    /// 修改配置的命令只写配置文件，正在运行的后台服务会在 2 秒内自动读取并生效。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class Commands
    {
        /// <summary>
        /// 等待后台服务启动或停止的最长时间（毫秒）
        /// </summary>
        private const int DaemonWaitMs = 8000;

        /// <summary>
        /// logs 命令默认显示的行数
        /// </summary>
        public const int DefaultLogLines = 40;

        /// <summary>
        /// 测试 PAC 时用来演示判定结果的地址
        /// </summary>
        private static readonly string[] SampleUrls = { "https://api.anthropic.com/", "https://github.com/", "https://pypi.org/" };

        /// <summary>
        /// 显示状态
        /// </summary>
        public static int Status()
        {
            foreach (string line in StatusReport.Build(AppConfigStore.Load()))
            {
                Console.WriteLine(line);
            }
            return 0;
        }

        /// <summary>
        /// 通过 launchd 启动后台服务
        /// </summary>
        public static int Start()
        {
            if (DaemonStatus.LoadRunning() != null)
            {
                ConsoleUi.Ok("后台服务已在运行");
                return 0;
            }
            WarnIfNotInstalled();
            if (!LaunchAgentManager.Start(out string message))
            {
                ConsoleUi.Error(message);
                return 1;
            }
            if (!WaitForDaemon(true))
            {
                ConsoleUi.Error("后台服务没有在 " + DaemonWaitMs / 1000 + " 秒内就绪，请运行 claude-pac-proxy logs 查看原因");
                return 1;
            }
            ConsoleUi.Ok("已启动后台服务，监听 " + AppConstants.ListenAddress + ":" + AppConfigStore.Load().ListenPort);
            return 0;
        }

        /// <summary>
        /// 停止后台服务（launchd 中的服务与前台运行的 run 都会停止）
        /// </summary>
        public static int Stop()
        {
            LaunchAgentManager.Stop(out _);
            DaemonStatus status = DaemonStatus.LoadRunning();
            if (status != null)
            {
                // 前台运行的 run（不在 launchd 中）：发送 SIGTERM，让它正常退出并撤销 CLI 用户设置接管
                ProcessRunner.Run("/bin/kill", new[] { "-TERM", status.Pid.ToString() }, out _);
            }
            if (!WaitForDaemon(false))
            {
                ConsoleUi.Error("后台服务没有在 " + DaemonWaitMs / 1000 + " 秒内退出");
                return 1;
            }
            ConsoleUi.Ok("后台服务已停止");
            AppConfig config = AppConfigStore.Load();
            if (MacTakeovers.IsActive(MacTakeovers.Policy, config.ListenPort))
            {
                ConsoleUi.Warn("托管策略仍指向本地代理：后台服务停止期间，Claude 的请求会连不上。需要时运行 claude-pac-proxy takeover policy off 撤销。");
            }
            return 0;
        }

        /// <summary>
        /// 重启后台服务
        /// </summary>
        public static int Restart()
        {
            int code = Stop();
            return code != 0 ? code : Start();
        }

        /// <summary>
        /// 开启或关闭开机自启
        /// </summary>
        public static int AutoStart(bool enabled)
        {
            if (enabled)
            {
                WarnIfNotInstalled();
            }
            LaunchAgentManager.SetAutoStart(enabled);
            ConsoleUi.Ok(enabled ? "已开启开机自启：登录后自动启动后台服务" : "已关闭开机自启（正在运行的后台服务不受影响）");
            return 0;
        }

        /// <summary>
        /// 显示 PAC 地址、缓存与地址记录
        /// </summary>
        public static int PacShow()
        {
            AppConfig config = AppConfigStore.Load();
            Console.WriteLine("当前地址：" + (config.ClaudePacUrl ?? "未设置"));
            if (config.ClaudePacUrl != null)
            {
                DateTime? cachedAt = PacCacheFiles.GetCacheTime(config.ClaudePacUrl);
                Console.WriteLine("本地缓存：" + (cachedAt.HasValue ? "保存于 " + cachedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "暂无") + "（" + (config.PacCacheEnabled ? "已启用" : "已关闭") + "）");
            }
            if (config.PacUrlHistory.Count > 0)
            {
                Console.WriteLine("用过的地址：");
                for (int i = 0; i < config.PacUrlHistory.Count; i++)
                {
                    Console.WriteLine("  " + (i + 1) + ". " + config.PacUrlHistory[i]);
                }
            }
            return 0;
        }

        /// <summary>
        /// 设置 PAC 地址：先测试能否下载（可跳过），测试失败时询问是否仍要保存
        /// </summary>
        public static int PacSet(string url, bool skipTest)
        {
            if (!IsValidPacUrl(url))
            {
                ConsoleUi.Error("地址需要以 http:// 或 https:// 开头：" + url);
                return 2;
            }
            url = url.Trim();
            if (!skipTest && !TestPac(url, false) && !ConsoleUi.Confirm("这个地址现在下载不到 PAC，仍要保存吗？", false))
            {
                ConsoleUi.Warn("未保存");
                return 1;
            }
            AppConfig config = AppConfigStore.Load();
            config.ClaudePacUrl = url;
            config.RememberPacUrl(url);
            AppConfigStore.Save(config);
            ConsoleUi.Ok("已保存脚本地址：" + url);
            HintDaemonApplies();
            return 0;
        }

        /// <summary>
        /// 测试 PAC 地址：直连下载、检查内容，并演示几个常见地址的判定结果；不指定时测试当前地址
        /// </summary>
        public static int PacTest(string url)
        {
            string target = url ?? AppConfigStore.Load().ClaudePacUrl;
            if (target == null)
            {
                ConsoleUi.Error("还没有设置脚本地址");
                return 2;
            }
            return TestPac(target, true) ? 0 : 1;
        }

        /// <summary>
        /// 从地址记录中删除一个地址（不影响当前使用的地址）
        /// </summary>
        public static int PacForget(string url)
        {
            AppConfig config = AppConfigStore.Load();
            if (!config.ForgetPacUrl(url))
            {
                ConsoleUi.Warn("地址记录中没有：" + url);
                return 1;
            }
            AppConfigStore.Save(config);
            ConsoleUi.Ok("已从记录中删除，当前使用的地址不受影响");
            return 0;
        }

        /// <summary>
        /// 开关“脚本地址下载不到时使用本地缓存”
        /// </summary>
        public static int SetCache(bool enabled)
        {
            AppConfig config = AppConfigStore.Load();
            config.PacCacheEnabled = enabled;
            AppConfigStore.Save(config);
            ConsoleUi.Ok(enabled ? "已开启：脚本地址下载不到时使用本地缓存" : "已关闭本地缓存（已有的缓存文件保留）");
            HintDaemonApplies();
            return 0;
        }

        /// <summary>
        /// 开关“PAC 走不通时阻止连接（不直连）”
        /// </summary>
        public static int SetBlock(bool enabled)
        {
            AppConfig config = AppConfigStore.Load();
            config.BlockWhenPacFails = enabled;
            AppConfigStore.Save(config);
            ConsoleUi.Ok(enabled
                ? "已开启：PAC 拿不到或 PAC 给出的代理都连不上时，Claude 的连接会被阻止，不再直连"
                : "已关闭：PAC 走不通时恢复为直连");
            HintDaemonApplies();
            return 0;
        }

        /// <summary>
        /// 显示两种接管方式的状态
        /// </summary>
        public static int TakeoverShow()
        {
            AppConfig config = AppConfigStore.Load();
            Console.WriteLine("托管策略（" + MacConstants.ManagedSettingsFilePath + "）：" + StatusReport.DescribeTakeover(config, MacTakeovers.Policy));
            ConsoleUi.Hint("接管桌面版 Code 会话、独立 CLI、IDE 插件，优先级最高；开关需要管理员密码，桌面版需重启才生效");
            Console.WriteLine("CLI 用户设置（" + AppConstants.CliSettingsFilePath + "）：" + StatusReport.DescribeTakeover(config, MacTakeovers.CliSettings));
            ConsoleUi.Hint("只接管独立 CLI 与 IDE 插件，新开的 CLI 立即生效；文件可能被其他工具改动");
            return 0;
        }

        /// <summary>
        /// 开启或关闭某种接管方式，并记住选择
        /// </summary>
        public static int Takeover(string which, bool enabled)
        {
            ITakeoverMechanism mechanism = ParseTakeover(which);
            if (mechanism == null)
            {
                ConsoleUi.Error("未知的接管方式：" + which + "（可选 policy、cli）");
                return 2;
            }
            AppConfig config = AppConfigStore.Load();
            if (!MacTakeovers.Apply(mechanism, enabled, config, out string error))
            {
                ConsoleUi.Error(error);
                return 1;
            }
            config.SetTakeoverEnabled(mechanism.Kind, enabled);
            AppConfigStore.Save(config);
            if (mechanism.Kind == TakeoverKind.Policy)
            {
                ConsoleUi.Ok(enabled ? "已接管 Claude Code（托管策略）：桌面版 Code 会话、CLI、IDE 插件会按 PAC 分流" : "已取消托管策略接管，托管设置已恢复为原来的内容");
                ConsoleUi.Hint("新开的 CLI 立即生效；Claude 桌面版需要重启");
                if (ClaudeDesktopMac.IsRunning() && ConsoleUi.Confirm("现在重启 Claude 桌面版吗？", false))
                {
                    RestartClaude();
                }
            }
            else
            {
                ConsoleUi.Ok(enabled ? "已接管 Claude Code CLI（已写入 " + AppConstants.CliSettingsFilePath + "）" : "已还原 " + AppConstants.CliSettingsFilePath + " 中的代理变量");
                ConsoleUi.Hint(enabled && MacTakeovers.IsActive(MacTakeovers.Policy, config.ListenPort) ? "托管策略开启期间，CLI 以托管策略为准" : "新开的 CLI 立即生效");
            }
            if (enabled && DaemonStatus.LoadRunning() == null)
            {
                ConsoleUi.Warn("后台服务没有运行：Claude 的请求会连不上本地代理。运行 claude-pac-proxy start 启动。");
            }
            return 0;
        }

        /// <summary>
        /// 用当前配置判定一个地址的路线（不需要后台服务，用于排查）
        /// </summary>
        public static int Resolve(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri))
            {
                ConsoleUi.Error("无法识别的地址：" + url);
                return 2;
            }
            AppConfig config = AppConfigStore.Load();
            MacPacResolver resolver = new MacPacResolver(new CfNetworkPacEvaluator());
            resolver.UpdateOptions(config.ClaudePacUrl, config.PacCacheEnabled);
            ResolveResult result = resolver.Resolve(uri.AbsoluteUri, uri.DnsSafeHost);
            bool blocked = config.BlockWhenPacFails && result.PacUnavailable;
            Console.WriteLine(uri.AbsoluteUri + " → " + result.Describe() + (blocked ? "（已开启阻止：本地代理会拒绝这个请求）" : string.Empty));
            if (resolver.LastPacError != null)
            {
                ConsoleUi.Hint(resolver.LastPacError);
            }
            return 0;
        }

        /// <summary>
        /// 显示今天日志的最后若干行；follow 为 true 时持续显示新内容，按 Ctrl+C 结束
        /// </summary>
        public static int Logs(int lines, bool follow)
        {
            string path = AppLogger.TodayLogFilePath();
            if (!File.Exists(path))
            {
                ConsoleUi.Warn("今天还没有日志：" + path);
                return 0;
            }
            ConsoleUi.Hint(path);
            string[] all = File.ReadAllLines(path, Encoding.UTF8);
            foreach (string line in all.Skip(Math.Max(0, all.Length - lines)))
            {
                Console.WriteLine(line);
            }
            if (!follow)
            {
                return 0;
            }
            using (ManualResetEventSlim stop = new ManualResetEventSlim(false))
            {
                Console.CancelKeyPress += (sender, e) => { e.Cancel = true; stop.Set(); };
                long position = new FileInfo(path).Length;
                while (!stop.Wait(1000))
                {
                    position = PrintAppended(path, position);
                }
            }
            return 0;
        }

        /// <summary>
        /// 显示配置文件位置与内容
        /// </summary>
        public static int ShowConfig()
        {
            AppConfigStore.Load();
            ConsoleUi.Hint(AppConstants.ConfigFilePath + "（修改后后台服务会自动读取，端口变化需要重启后台服务）");
            Console.WriteLine(File.ReadAllText(AppConstants.ConfigFilePath, Encoding.UTF8));
            return 0;
        }

        /// <summary>
        /// 用默认文本编辑器打开配置文件
        /// </summary>
        public static int EditConfig()
        {
            AppConfigStore.Save(AppConfigStore.Load());
            int code = ProcessRunner.Run("/usr/bin/open", new[] { "-t", AppConstants.ConfigFilePath }, out string output);
            if (code != 0)
            {
                ConsoleUi.Error("打开配置文件失败：" + output);
            }
            return code == 0 ? 0 : 1;
        }

        /// <summary>
        /// 重启 Claude 桌面版
        /// </summary>
        public static int RestartClaude()
        {
            bool ok = ClaudeDesktopMac.Restart(out string message);
            if (ok)
            {
                ConsoleUi.Ok(message);
            }
            else
            {
                ConsoleUi.Error(message);
            }
            return ok ? 0 : 1;
        }

        /// <summary>
        /// 把当前可执行文件复制到 ~/.local/bin/claude-pac-proxy，并去掉下载时附带的隔离属性
        /// </summary>
        public static int Install()
        {
            string target = Path.Combine(MacConstants.InstallDirectory, MacConstants.CommandName);
            string self = Environment.ProcessPath;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.Ordinal))
            {
                Directory.CreateDirectory(MacConstants.InstallDirectory);
                File.Copy(self, target, true);
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            // 去掉浏览器下载时附带的隔离属性（没有时会报错，忽略）
            ProcessRunner.Run("/usr/bin/xattr", new[] { "-d", "com.apple.quarantine", target }, out _);
            ConsoleUi.Ok("已安装到 " + target);
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            if (!path.Split(':').Any(p => string.Equals(p.TrimEnd('/'), MacConstants.InstallDirectory, StringComparison.Ordinal)))
            {
                ConsoleUi.Warn(MacConstants.InstallDirectory + " 不在 PATH 中。在 ~/.zshrc 末尾加上下面一行后重新打开终端：");
                Console.WriteLine("  export PATH=\"$HOME/.local/bin:$PATH\"");
            }
            ConsoleUi.Hint("接下来运行 " + MacConstants.CommandName + " 打开菜单，或运行 " + MacConstants.CommandName + " start 启动后台服务");
            return 0;
        }

        /// <summary>
        /// 恢复默认：撤销两种接管（托管策略需要管理员密码）、停止并删除后台服务、关闭配置中的接管
        /// </summary>
        public static int Restore(bool assumeYes)
        {
            if (!assumeYes && !ConsoleUi.Confirm("将撤销接管、停止并删除后台服务。继续吗？", false))
            {
                return 1;
            }
            AppConfig config = AppConfigStore.Load();
            bool ok = true;
            if (MacTakeovers.IsActive(MacTakeovers.Policy, config.ListenPort) || File.Exists(MacConstants.ManagedSettingsBackupFilePath))
            {
                ok &= ManagedSettingsFileTakeover.HasPrivilege
                    ? RunGuarded(() => MacTakeovers.Policy.RemoveAll(config.ListenPort), "清除托管设置")
                    : MacTakeovers.RunPrivileged(MacTakeovers.ActionRemoveAll, config, out _);
            }
            ok &= RunGuarded(() => MacTakeovers.CliSettings.RemoveAll(config.ListenPort), "清除 CLI 用户设置中的代理变量");
            ok &= RunGuarded(LaunchAgentManager.Remove, "删除后台服务");
            DaemonStatus status = DaemonStatus.LoadRunning();
            if (status != null)
            {
                ProcessRunner.Run("/bin/kill", new[] { "-TERM", status.Pid.ToString() }, out _);
            }
            foreach (ITakeoverMechanism mechanism in MacTakeovers.All)
            {
                config.SetTakeoverEnabled(mechanism.Kind, false);
            }
            AppConfigStore.Save(config);
            if (ok)
            {
                ConsoleUi.Ok("已恢复默认：撤销了接管，删除了后台服务。PAC 地址等设置保留在 " + AppConstants.ConfigFilePath);
                ConsoleUi.Hint("Claude 桌面版需要重启才恢复原来的网络行为");
            }
            else
            {
                ConsoleUi.Error("部分步骤失败，详见日志");
            }
            return ok ? 0 : 1;
        }

        /// <summary>
        /// 按名称取得接管方式：policy（托管策略）或 cli（CLI 用户设置）
        /// </summary>
        public static ITakeoverMechanism ParseTakeover(string which)
        {
            switch ((which ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "policy":
                    return MacTakeovers.Policy;
                case "cli":
                    return MacTakeovers.CliSettings;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 下载并检查 PAC，演示几个地址的判定结果；返回能否用
        /// </summary>
        private static bool TestPac(string url, bool showSamples)
        {
            Console.WriteLine("正在直连下载：" + url);
            try
            {
                Stopwatch watch = Stopwatch.StartNew();
                byte[] content = PacDownloader.Download(url, out int statusCode);
                if (!PacDownloader.LooksLikePac(content))
                {
                    ConsoleUi.Error("下载成功（HTTP " + statusCode + "，" + content.Length + " 字节），但内容里没有 FindProxyForURL，不像 PAC 脚本");
                    return false;
                }
                ConsoleUi.Ok("可以使用：HTTP " + statusCode + "，" + content.Length + " 字节，耗时 " + watch.ElapsedMilliseconds + " 毫秒");
                if (showSamples)
                {
                    ShowSampleRoutes(PacDownloader.DecodeText(content));
                }
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error("测试 PAC 地址失败：" + url, ex);
                ConsoleUi.Error("下载失败：" + ex.GetBaseException().Message);
                return false;
            }
        }

        /// <summary>
        /// 用下载到的脚本演示几个常见地址的判定结果
        /// </summary>
        private static void ShowSampleRoutes(string script)
        {
            CfNetworkPacEvaluator evaluator = new CfNetworkPacEvaluator();
            foreach (string sample in SampleUrls)
            {
                List<ProxyRoute> routes = evaluator.Evaluate(script, sample, out string skipped, out string error);
                ConsoleUi.Hint(sample + " → " + DescribeSampleRoutes(routes, skipped, error));
            }
        }

        /// <summary>
        /// 演示判定结果的文字：执行失败、没有可用路线（会被阻止）或候选路线列表
        /// </summary>
        private static string DescribeSampleRoutes(List<ProxyRoute> routes, string skipped, string error)
        {
            if (routes == null)
            {
                return "执行失败：" + error;
            }
            if (routes.Count == 0)
            {
                return "没有本程序能用的路线" + (skipped == null ? string.Empty : "（" + skipped + "）") + "，开启阻止时会被阻止";
            }
            return string.Join("; ", routes);
        }

        /// <summary>
        /// 地址是否为 http/https 绝对地址
        /// </summary>
        private static bool IsValidPacUrl(string url)
        {
            return Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        /// <summary>
        /// 提示配置会被正在运行的后台服务自动读取；没有运行时提示启动
        /// </summary>
        private static void HintDaemonApplies()
        {
            ConsoleUi.Hint(DaemonStatus.LoadRunning() != null ? "后台服务会在 2 秒内自动生效" : "后台服务没有运行，运行 claude-pac-proxy start 启动");
        }

        /// <summary>
        /// 可执行文件不在推荐的安装位置时提醒先安装（launchd 会记住启动时的路径）
        /// </summary>
        private static void WarnIfNotInstalled()
        {
            string self = Environment.ProcessPath ?? string.Empty;
            if (self.Contains("/AppTranslocation/", StringComparison.Ordinal) || self.Contains("/Downloads/", StringComparison.Ordinal))
            {
                ConsoleUi.Warn("当前程序位于临时或下载目录（" + self + "），后台服务会一直使用这个路径。建议先运行 install 安装到 " + MacConstants.InstallDirectory + "。");
            }
        }

        /// <summary>
        /// 等待后台服务进入运行或停止状态
        /// </summary>
        private static bool WaitForDaemon(bool running)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < DaemonWaitMs)
            {
                if ((DaemonStatus.LoadRunning() != null) == running)
                {
                    return true;
                }
                Thread.Sleep(300);
            }
            return false;
        }

        /// <summary>
        /// 输出文件从指定位置起新增的内容，返回新的位置
        /// </summary>
        private static long PrintAppended(string path, long position)
        {
            long length = new FileInfo(path).Length;
            if (length <= position)
            {
                return length;
            }
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                stream.Seek(position, SeekOrigin.Begin);
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    Console.Write(reader.ReadToEnd());
                }
            }
            return length;
        }

        /// <summary>
        /// 执行一个步骤，失败时记日志并返回 false
        /// </summary>
        private static bool RunGuarded(Action action, string stepName)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error(stepName + "失败", ex);
                ConsoleUi.Error(stepName + "失败：" + ex.Message);
                return false;
            }
        }
    }
}
