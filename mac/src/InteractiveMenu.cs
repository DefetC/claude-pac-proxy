using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// 交互菜单（直接运行 claude-pac-proxy 时显示）：顶部是状态，下面是编号菜单，结构对应 Windows 版的托盘菜单。
    /// 每次操作后重新读取状态并刷新菜单，输入 0 或直接回车退出（后台服务继续运行）。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class InteractiveMenu
    {
        /// <summary>
        /// 显示菜单并处理输入，直到用户退出
        /// </summary>
        public static int Run()
        {
            while (true)
            {
                AppConfig config = AppConfigStore.Load();
                List<MenuEntry> entries = BuildEntries(config);
                Console.WriteLine();
                Console.WriteLine(ConsoleUi.Separator);
                foreach (string line in StatusReport.Build(config))
                {
                    Console.WriteLine(line);
                }
                Console.WriteLine(ConsoleUi.Separator);
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i].GroupStart && i > 0)
                    {
                        Console.WriteLine();
                    }
                    Console.WriteLine(string.Format("{0,3}. {1}", i + 1, entries[i].Text));
                }
                Console.WriteLine("  0. 退出菜单（后台服务继续运行）");
                string input = ConsoleUi.Prompt("请输入编号：");
                if (string.IsNullOrEmpty(input) || input == "0" || input.Equals("q", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }
                if (!int.TryParse(input, out int choice) || choice < 1 || choice > entries.Count)
                {
                    ConsoleUi.Warn("没有这个编号：" + input);
                    continue;
                }
                Console.WriteLine();
                entries[choice - 1].Action();
            }
        }

        /// <summary>
        /// 按当前状态生成菜单项（勾选状态、启动或停止的文字随状态变化）
        /// </summary>
        private static List<MenuEntry> BuildEntries(AppConfig config)
        {
            bool running = DaemonStatus.LoadRunning() != null;
            bool policyActive = MacTakeovers.IsActive(MacTakeovers.Policy, config.ListenPort);
            bool cliActive = MacTakeovers.IsActive(MacTakeovers.CliSettings, config.ListenPort);
            List<MenuEntry> entries = new List<MenuEntry>();
            // 接管 Claude
            entries.Add(new MenuEntry(Check(policyActive) + " 接管 Claude Code（托管策略：桌面版 Code 会话 + CLI，需要管理员密码）" + Drift(config, TakeoverKind.Policy, policyActive),
                () => Commands.Takeover("policy", !policyActive), true));
            entries.Add(new MenuEntry(Check(cliActive) + " 接管 Claude Code CLI（写入用户设置 settings.json）" + Drift(config, TakeoverKind.CliSettings, cliActive),
                () => Commands.Takeover("cli", !cliActive), false));
            // Claude 的 PAC 规则
            entries.Add(new MenuEntry("    编辑脚本地址…", () => EditPacUrl(config), true));
            entries.Add(new MenuEntry("    测试脚本地址", () => Commands.PacTest(null), false));
            entries.Add(new MenuEntry(Check(config.PacCacheEnabled) + " 脚本地址下载不到时使用本地缓存", () => Commands.SetCache(!config.PacCacheEnabled), false));
            entries.Add(new MenuEntry(Check(config.BlockWhenPacFails) + " PAC 走不通时阻止连接（不直连）", () => Commands.SetBlock(!config.BlockWhenPacFails), false));
            // 后台服务
            entries.Add(new MenuEntry(running ? "    停止后台服务" : "    启动后台服务", () => { if (running) { Commands.Stop(); } else { Commands.Start(); } }, true));
            entries.Add(new MenuEntry("    重启后台服务", () => Commands.Restart(), false));
            entries.Add(new MenuEntry(Check(LaunchAgentManager.IsAutoStartEnabled()) + " 开机自启（登录后自动启动后台服务）", () => Commands.AutoStart(!LaunchAgentManager.IsAutoStartEnabled()), false));
            // Claude 桌面版与其他
            entries.Add(new MenuEntry(ClaudeDesktopMac.IsRunning() ? "    重启 Claude 桌面版" : "    启动 Claude 桌面版", () => Commands.RestartClaude(), true));
            entries.Add(new MenuEntry("    查看最近日志", () => Commands.Logs(Commands.DefaultLogLines, false), false));
            entries.Add(new MenuEntry("    打开配置文件", () => Commands.EditConfig(), false));
            entries.Add(new MenuEntry("    恢复默认（撤销接管并删除后台服务）", () => Commands.Restore(false), false));
            return entries;
        }

        /// <summary>
        /// 编辑脚本地址：列出用过的地址，可输入编号选择或直接输入新地址；保存前自动测试
        /// </summary>
        private static void EditPacUrl(AppConfig config)
        {
            Console.WriteLine("当前地址：" + (config.ClaudePacUrl ?? "未设置"));
            for (int i = 0; i < config.PacUrlHistory.Count; i++)
            {
                Console.WriteLine("  " + (i + 1) + ". " + config.PacUrlHistory[i]);
            }
            string input = ConsoleUi.Prompt(config.PacUrlHistory.Count > 0 ? "输入编号选择用过的地址，或输入新地址（直接回车取消）：" : "输入 PAC 地址（直接回车取消）：");
            if (string.IsNullOrEmpty(input))
            {
                return;
            }
            if (int.TryParse(input, out int index) && index >= 1 && index <= config.PacUrlHistory.Count)
            {
                input = config.PacUrlHistory[index - 1];
            }
            Commands.PacSet(input, false);
        }

        /// <summary>
        /// 勾选框文字
        /// </summary>
        private static string Check(bool value)
        {
            return value ? "[✔]" : "[ ]";
        }

        /// <summary>
        /// 配置开启但值被其他程序改掉时的提示
        /// </summary>
        private static string Drift(AppConfig config, TakeoverKind kind, bool active)
        {
            return !active && config.IsTakeoverEnabled(kind) ? "  · 已被改动，选择此项重新写入" : string.Empty;
        }
    }
}
