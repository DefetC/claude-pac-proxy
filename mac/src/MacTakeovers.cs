using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS 版的两种接管方式及开关入口：托管策略（需要管理员权限，通过 sudo 调用内部命令完成）、
    /// CLI 用户设置（直接修改当前用户的 settings.json）。
    /// macOS 版暂不支持“桌面版代理策略”（egressProxyUrl 需要 MDM 或管理员写入受管偏好设置，见 README 的二次开发说明）。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class MacTakeovers
    {
        /// <summary>
        /// 内部命令的动作：开启
        /// </summary>
        public const string ActionEnable = "enable";

        /// <summary>
        /// 内部命令的动作：关闭
        /// </summary>
        public const string ActionDisable = "disable";

        /// <summary>
        /// 内部命令的动作：彻底清除
        /// </summary>
        public const string ActionRemoveAll = "remove-all";

        /// <summary>
        /// 托管策略
        /// </summary>
        public static readonly ManagedSettingsFileTakeover Policy = new ManagedSettingsFileTakeover();

        /// <summary>
        /// CLI 用户设置
        /// </summary>
        public static readonly CliSettingsTakeover CliSettings = new CliSettingsTakeover();

        /// <summary>
        /// macOS 版支持的全部接管方式（按菜单顺序）
        /// </summary>
        public static readonly IReadOnlyList<ITakeoverMechanism> All = new List<ITakeoverMechanism> { Policy, CliSettings }.AsReadOnly();

        /// <summary>
        /// 判断某种接管方式当前是否生效（读取失败时视为未生效）
        /// </summary>
        public static bool IsActive(ITakeoverMechanism mechanism, int port)
        {
            try
            {
                return mechanism.IsActive(port);
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取接管状态失败：" + mechanism.ShortName, ex);
                return false;
            }
        }

        /// <summary>
        /// 由普通用户执行开启或关闭：托管策略通过 sudo 以管理员身份执行（会在终端里询问登录密码），
        /// CLI 用户设置直接执行。成功返回 true，失败时给出原因
        /// </summary>
        public static bool Apply(ITakeoverMechanism mechanism, bool enable, AppConfig config, out string error)
        {
            error = null;
            try
            {
                if (mechanism.Kind == TakeoverKind.Policy && !ManagedSettingsFileTakeover.HasPrivilege)
                {
                    return RunPrivileged(enable ? ActionEnable : ActionDisable, config, out error);
                }
                if (enable)
                {
                    mechanism.Enable(config.ListenPort, config.NoProxy);
                }
                else
                {
                    mechanism.Disable(config.ListenPort);
                }
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error((enable ? "接管失败：" : "取消接管失败：") + mechanism.ShortName, ex);
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 用 sudo 以管理员身份调用本程序的内部命令修改托管设置
        /// </summary>
        public static bool RunPrivileged(string action, AppConfig config, out string error)
        {
            string self = Environment.ProcessPath;
            List<string> arguments = new List<string>
            {
                // sudo 询问密码时的提示
                "-p", "[sudo] 修改 Claude Code 托管设置需要管理员权限，请输入 %u 的登录密码：",
                self,
                // 内部命令：以管理员身份修改托管设置
                MacConstants.PrivilegedCommand,
                action,
                config.ListenPort.ToString(),
                config.NoProxy ?? AppConstants.DefaultNoProxy
            };
            int exitCode = ProcessRunner.RunInteractive("/usr/bin/sudo", arguments);
            error = exitCode == 0 ? null : "以管理员身份修改托管设置失败（退出码 " + exitCode + "）";
            return exitCode == 0;
        }

        /// <summary>
        /// 内部命令（由 sudo 以管理员身份调用）：按动作修改托管设置；返回进程退出码
        /// </summary>
        public static int ExecutePrivileged(string[] args)
        {
            // 以 root 运行时不写日志文件，避免在用户目录下留下属主为 root 的文件
            AppLogger.FileLoggingEnabled = false;
            if (!ManagedSettingsFileTakeover.HasPrivilege)
            {
                Console.Error.WriteLine("内部命令需要管理员权限。");
                return 2;
            }
            if (args.Length < 4 || !int.TryParse(args[2], out int port))
            {
                Console.Error.WriteLine("内部命令参数不正确。");
                return 2;
            }
            string action = args[1];
            string noProxy = args[3];
            try
            {
                switch (action)
                {
                    // 开启
                    case ActionEnable:
                        Policy.Enable(port, noProxy);
                        break;
                    // 关闭
                    case ActionDisable:
                        Policy.Disable(port);
                        break;
                    // 彻底清除
                    case ActionRemoveAll:
                        Policy.RemoveAll(port);
                        break;
                    default:
                        Console.Error.WriteLine("未知的动作：" + action);
                        return 2;
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("修改托管设置失败：" + ex.Message);
                return 1;
            }
        }
    }
}
