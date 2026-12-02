using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace ClaudePacProxy
{
    /// <summary>
    /// 程序入口
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class Program
    {
        /// <summary>
        /// 等待其他实例退出的最长时间（毫秒）
        /// </summary>
        private const int WaitForExitMs = 5000;

        /// <summary>
        /// 程序入口：带 --restore 参数时执行“彻底恢复默认”，否则以托盘程序运行（单实例）
        /// </summary>
        [STAThread]
        public static void Main(string[] args)
        {
            // 用系统自带 csc 编译的程序没有目标框架标记，运行时按旧兼容模式只开 SSL3/TLS 1.0，下载 https 地址的 PAC 会失败；
            // 显式开启 TLS 1.2 与 TLS 1.3（必须在第一次发起网络请求之前设置）
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 恢复默认参数
            if (args.Length > 0 && string.Equals(args[0], AppConstants.RestoreArgument, StringComparison.OrdinalIgnoreCase))
            {
                RestoreDefaults();
                return;
            }
            bool createdNew;
            // 单实例互斥量名称
            using (Mutex mutex = new Mutex(true, AppConstants.SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("Claude PAC 代理已经在运行，请在任务栏右下角的托盘区找到它。", AppConstants.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += OnThreadException;
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                // 程序版本号
                AppLogger.Info("程序启动，版本 " + AppConstants.AppVersion + "，路径 " + Application.ExecutablePath);
                Application.Run(new TrayApplication());
                AppLogger.Info("程序已退出");
            }
        }

        /// <summary>
        /// 彻底恢复默认：结束正在运行的实例，清除 Claude 托管设置与备份，并关闭配置中的接管
        /// </summary>
        private static void RestoreDefaults()
        {
            try
            {
                StopOtherInstances();
                AppConfig config = AppConfigStore.Load();
                // 三种接管方式逐一清除，并关闭配置中的接管
                foreach (ITakeoverMechanism mechanism in TakeoverMechanisms.All)
                {
                    mechanism.RemoveAll(config.ListenPort);
                    config.SetTakeoverEnabled(mechanism.Kind, false);
                }
                AppConfigStore.Save(config);
                MessageBox.Show(
                    "已恢复默认：\n\n" +
                    "· 已退出 Claude PAC 代理\n" +
                    "· 已清除注册表中的 Claude 托管设置（HKCU\\SOFTWARE\\Policies\\ClaudeCode）\n" +
                    "· 已撤销本程序写入的桌面版代理策略（HKCU\\SOFTWARE\\Policies\\Claude 的 egressProxyUrl）\n" +
                    "· 已撤销本程序写入 Claude Code 用户设置（settings.json）的代理变量\n" +
                    "· 下次启动本程序时不会自动接管 Claude\n\n" +
                    "Windows 代理设置未做任何改动。请重启 Claude 使其生效。",
                    AppConstants.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppLogger.Error("恢复默认失败", ex);
                MessageBox.Show("恢复默认失败：" + ex.Message, AppConstants.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// 结束当前用户正在运行的其他实例
        /// </summary>
        private static void StopOtherInstances()
        {
            int currentId = Process.GetCurrentProcess().Id;
            // 程序进程名
            foreach (Process process in Process.GetProcessesByName(AppConstants.AppProcessName))
            {
                using (process)
                {
                    if (process.Id == currentId)
                    {
                        continue;
                    }
                    try
                    {
                        process.Kill();
                        process.WaitForExit(WaitForExitMs);
                        AppLogger.Info("恢复默认：已结束正在运行的实例，进程 " + process.Id);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error("恢复默认：结束正在运行的实例失败，进程 " + process.Id, ex);
                    }
                }
            }
        }

        /// <summary>
        /// 界面线程未处理异常：记录日志，程序继续运行
        /// </summary>
        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            AppLogger.Error("界面线程发生未处理异常", e.Exception);
        }

        /// <summary>
        /// 后台线程未处理异常：程序即将退出，先撤销对 Claude 的接管，避免 Claude 指向已不存在的本地端口
        /// </summary>
        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            AppLogger.Error("发生未处理异常，程序即将退出", e.ExceptionObject as Exception);
            AppConfig config;
            try
            {
                config = AppConfigStore.Load();
            }
            catch (Exception ex)
            {
                AppLogger.Error("异常退出前读取配置失败，无法撤销接管", ex);
                return;
            }
            // 三种接管方式逐一撤销，某一种失败不影响其他
            foreach (ITakeoverMechanism mechanism in TakeoverMechanisms.All)
            {
                try
                {
                    mechanism.Disable(config.ListenPort);
                }
                catch (Exception ex)
                {
                    AppLogger.Error("异常退出前撤销接管失败：" + mechanism.ShortName, ex);
                }
            }
        }
    }
}
