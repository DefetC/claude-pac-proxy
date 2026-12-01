using System.IO;

namespace ClaudePacProxy
{
    /// <summary>
    /// 接管方式二：Claude 桌面版代理策略。在 HKCU\SOFTWARE\Policies\Claude 写入 egressProxyUrl，
    /// 桌面版自身流量（聊天页、Cowork）及其运行的会话都走本地代理；独立 CLI 不读取这个值。
    /// 桌面版只在启动时读取一次，开关后需要重启桌面版。
    /// HKLM\SOFTWARE\Policies\Claude 下有任何值时，桌面版忽略整个 HKCU 策略，此方式不生效。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public class DesktopEgressTakeover : ITakeoverMechanism
    {
        /// <summary>
        /// 接管方式：桌面版代理策略
        /// </summary>
        public TakeoverKind Kind
        {
            get { return TakeoverKind.DesktopEgress; }
        }

        /// <summary>
        /// 简短名称
        /// </summary>
        public string ShortName
        {
            get { return "桌面版代理"; }
        }

        /// <summary>
        /// 机器级桌面版策略是否存在（存在时 HKCU 下的策略被桌面版忽略）
        /// </summary>
        public static bool MachinePolicyPresent()
        {
            // Claude 桌面版策略所在的注册表路径
            return UserRegistryValue.MachineKeyHasValues(AppConstants.DesktopPolicyRegistryPath);
        }

        /// <summary>
        /// 桌面版策略中是否另外设置了 PAC 地址（PAC 地址优先于固定代理，本程序写入的固定代理会被忽略）
        /// </summary>
        public static bool PacUrlPresent()
        {
            // Claude 桌面版策略所在的注册表路径；PAC 地址值名称
            return !string.IsNullOrWhiteSpace(UserRegistryValue.Read(AppConstants.DesktopPolicyRegistryPath, AppConstants.DesktopEgressPacValueName));
        }

        /// <summary>
        /// egressProxyUrl 是否指向本地代理
        /// </summary>
        public bool IsActive(int port)
        {
            return ProxyEnvJson.IsLocalProxyUrl(ReadValue(), port);
        }

        /// <summary>
        /// egressProxyUrl 当前值（用于记录日志）
        /// </summary>
        public string DescribeCurrentValue()
        {
            return ReadValue() ?? "（不存在）";
        }

        /// <summary>
        /// 写入 egressProxyUrl；第一次写入前备份原值。NO_PROXY 由桌面版自行处理（会话默认只含本机地址），这里不用
        /// </summary>
        public void Enable(int port, string noProxy)
        {
            string current = ReadValue();
            // 第一次接管前备份原值（原值已指向本地代理时视为不存在，避免把本程序写入的值当成原值）
            if (!File.Exists(AppConstants.DesktopEgressBackupFilePath))
            {
                string original = ProxyEnvJson.IsLocalProxyUrl(current, port) ? null : current;
                ValueBackupFile.Save(AppConstants.DesktopEgressBackupFilePath, original);
                AppLogger.Info("已备份 Claude 桌面版代理策略原值：" + (original ?? "（不存在）"));
            }
            string proxyUrl = ProxyEnvJson.BuildProxyUrl(port);
            // Claude 桌面版策略所在的注册表路径；固定代理值名称
            UserRegistryValue.Write(AppConstants.DesktopPolicyRegistryPath, AppConstants.DesktopEgressProxyValueName, proxyUrl);
            AppLogger.Info("已接管 Claude 桌面版（桌面版代理策略）：egressProxyUrl=" + proxyUrl + "，重启桌面版后生效");
            if (MachinePolicyPresent())
            {
                AppLogger.Warn("HKLM\\" + AppConstants.DesktopPolicyRegistryPath + " 下存在机器级策略，桌面版会忽略 HKCU 下的 egressProxyUrl");
            }
            if (PacUrlPresent())
            {
                AppLogger.Warn("桌面版策略中设置了 egressProxyPacUrl，它优先于 egressProxyUrl，本地代理不会生效");
            }
        }

        /// <summary>
        /// 撤销：有备份时恢复原值；没有备份时只在指向本地代理时删除
        /// </summary>
        public void Disable(int port)
        {
            if (File.Exists(AppConstants.DesktopEgressBackupFilePath))
            {
                string original = ValueBackupFile.Load(AppConstants.DesktopEgressBackupFilePath);
                RestoreValue(original);
                File.Delete(AppConstants.DesktopEgressBackupFilePath);
                AppLogger.Info("已取消接管 Claude 桌面版（桌面版代理策略），egressProxyUrl 已恢复为：" + (original ?? "（不存在）") + "，重启桌面版后生效");
                return;
            }
            if (!IsActive(port))
            {
                return;
            }
            RestoreValue(null);
            AppLogger.Info("已取消接管 Claude 桌面版（桌面版代理策略，没有备份，已删除 egressProxyUrl）");
        }

        /// <summary>
        /// 彻底清除：删除本程序写入的 egressProxyUrl（指向本地代理时）及备份
        /// </summary>
        public void RemoveAll(int port)
        {
            if (File.Exists(AppConstants.DesktopEgressBackupFilePath))
            {
                Disable(port);
            }
            else if (IsActive(port))
            {
                RestoreValue(null);
            }
            AppLogger.Info("已清除 Claude 桌面版代理策略中本程序写入的内容");
        }

        /// <summary>
        /// 读取 egressProxyUrl；不存在时返回空
        /// </summary>
        private static string ReadValue()
        {
            // Claude 桌面版策略所在的注册表路径；固定代理值名称
            return UserRegistryValue.Read(AppConstants.DesktopPolicyRegistryPath, AppConstants.DesktopEgressProxyValueName);
        }

        /// <summary>
        /// 恢复为指定原值；原值为空时删除（键下没有其他值时一并删除键）
        /// </summary>
        private static void RestoreValue(string original)
        {
            if (original != null)
            {
                // Claude 桌面版策略所在的注册表路径；固定代理值名称
                UserRegistryValue.Write(AppConstants.DesktopPolicyRegistryPath, AppConstants.DesktopEgressProxyValueName, original);
                return;
            }
            // Claude 桌面版策略所在的注册表路径；固定代理值名称
            UserRegistryValue.Delete(AppConstants.DesktopPolicyRegistryPath, AppConstants.DesktopEgressProxyValueName);
        }
    }
}
