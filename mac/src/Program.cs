using System;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS 版入口：不带参数时显示交互菜单，带参数时执行对应的子命令
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class Program
    {
        /// <summary>
        /// 帮助文字
        /// </summary>
        private const string HelpText =
@"用法：claude-pac-proxy [命令]

不带命令时显示交互菜单。

后台服务
  start | stop | restart        启动、停止、重启后台服务（由 launchd 管理）
  autostart on|off              开机自启（登录后自动启动后台服务）
  status                        查看状态
  run                           在前台运行后台服务（launchd 使用，也可用于调试，Ctrl+C 停止）

Claude 的 PAC 规则
  pac                           查看当前地址、缓存与用过的地址
  pac set <地址> [--no-test]     设置 PAC 地址（默认先测试能否下载）
  pac test [地址]                测试 PAC 地址，并演示几个常见地址的判定结果
  pac forget <地址>              从地址记录中删除一个地址
  cache on|off                  脚本地址下载不到时使用本地缓存（默认开）
  block on|off                  PAC 走不通时阻止连接、不直连（默认开）
  resolve <网址>                 用当前规则判定一个网址走哪条路线

接管 Claude
  takeover                      查看两种接管方式的状态
  takeover policy on|off        托管策略：桌面版 Code 会话 + CLI（需要管理员密码，桌面版需重启）
  takeover cli on|off           CLI 用户设置：只接管独立 CLI 与 IDE 插件

其他
  restart-claude                重启 Claude 桌面版
  logs [-f] [-n 行数]            查看今天的日志（-f 持续显示新内容）
  config [edit]                 查看配置文件（edit 用文本编辑器打开）
  install                       安装到 ~/.local/bin/claude-pac-proxy
  restore [--yes]               恢复默认：撤销接管、删除后台服务
  version                       显示版本号";

        /// <summary>
        /// 程序入口
        /// </summary>
        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            try
            {
                return Dispatch(args);
            }
            catch (Exception ex)
            {
                AppLogger.Error("命令执行失败：" + string.Join(" ", args), ex);
                ConsoleUi.Error(ex.GetBaseException().Message);
                return 1;
            }
        }

        /// <summary>
        /// 按第一个参数分派子命令
        /// </summary>
        private static int Dispatch(string[] args)
        {
            if (args.Length == 0)
            {
                if (!ConsoleUi.IsInteractive)
                {
                    Console.WriteLine(HelpText);
                    return 0;
                }
                return InteractiveMenu.Run();
            }
            string command = args[0].ToLowerInvariant();
            switch (command)
            {
                case "menu":
                    return InteractiveMenu.Run();
                case "run":
                    return new Daemon().Run();
                case "start":
                    return Commands.Start();
                case "stop":
                    return Commands.Stop();
                case "restart":
                    return Commands.Restart();
                case "status":
                    return Commands.Status();
                case "autostart":
                    return WithSwitch(args, 1, Commands.AutoStart);
                case "pac":
                    return DispatchPac(args);
                case "cache":
                    return WithSwitch(args, 1, Commands.SetCache);
                case "block":
                    return WithSwitch(args, 1, Commands.SetBlock);
                case "resolve":
                    return args.Length >= 2 ? Commands.Resolve(args[1]) : Usage("resolve <网址>");
                case "takeover":
                    if (args.Length == 1)
                    {
                        return Commands.TakeoverShow();
                    }
                    return args.Length >= 3 && TryParseSwitch(args[2], out bool on) ? Commands.Takeover(args[1], on) : Usage("takeover policy|cli on|off");
                case "restart-claude":
                    return Commands.RestartClaude();
                case "logs":
                    return Commands.Logs(ParseLines(args), Array.IndexOf(args, "-f") > 0);
                case "config":
                    return args.Length >= 2 && args[1] == "edit" ? Commands.EditConfig() : Commands.ShowConfig();
                case "install":
                    return Commands.Install();
                case "restore":
                    return Commands.Restore(Array.IndexOf(args, "--yes") > 0);
                case "version":
                case "--version":
                case "-v":
                    Console.WriteLine(MacConstants.CommandName + " " + MacConstants.MacVersion);
                    return 0;
                case "help":
                case "--help":
                case "-h":
                    Console.WriteLine(HelpText);
                    return 0;
                // 内部命令：以管理员身份修改托管设置
                case MacConstants.PrivilegedCommand:
                    return MacTakeovers.ExecutePrivileged(args);
                default:
                    ConsoleUi.Error("未知的命令：" + args[0]);
                    Console.WriteLine(HelpText);
                    return 2;
            }
        }

        /// <summary>
        /// 分派 pac 的子命令
        /// </summary>
        private static int DispatchPac(string[] args)
        {
            if (args.Length == 1)
            {
                return Commands.PacShow();
            }
            switch (args[1].ToLowerInvariant())
            {
                case "set":
                    return args.Length >= 3 ? Commands.PacSet(args[2], Array.IndexOf(args, "--no-test") > 0) : Usage("pac set <地址>");
                case "test":
                    return Commands.PacTest(args.Length >= 3 ? args[2] : null);
                case "forget":
                    return args.Length >= 3 ? Commands.PacForget(args[2]) : Usage("pac forget <地址>");
                default:
                    return Usage("pac [set|test|forget]");
            }
        }

        /// <summary>
        /// 执行带 on/off 参数的命令
        /// </summary>
        private static int WithSwitch(string[] args, int index, Func<bool, int> action)
        {
            return args.Length > index && TryParseSwitch(args[index], out bool on) ? action(on) : Usage(args[0] + " on|off");
        }

        /// <summary>
        /// 解析 on/off
        /// </summary>
        private static bool TryParseSwitch(string value, out bool on)
        {
            on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            return on || string.Equals(value, "off", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 解析 logs 的 -n 参数
        /// </summary>
        private static int ParseLines(string[] args)
        {
            int index = Array.IndexOf(args, "-n");
            return index > 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int lines) && lines > 0 ? lines : Commands.DefaultLogLines;
        }

        /// <summary>
        /// 输出用法错误
        /// </summary>
        private static int Usage(string usage)
        {
            ConsoleUi.Error("用法：" + MacConstants.CommandName + " " + usage);
            return 2;
        }
    }
}
