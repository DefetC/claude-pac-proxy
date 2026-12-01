using System.Collections.Generic;
using System.IO;

namespace ClaudePacProxy
{
    /// <summary>
    /// 接管方式一：Claude Code 托管策略。在 HKCU\SOFTWARE\Policies\ClaudeCode 的 Settings（JSON）的 env 中
    /// 写入 HTTPS_PROXY / HTTP_PROXY / NO_PROXY。桌面版 Code 会话、独立 CLI、IDE 插件都会读取，
    /// 优先级高于用户设置。第一次接管前备份原值，取消接管时原样恢复；只改 env 下这三项，不动其他字段。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class ClaudeTakeover : ITakeoverMechanism
    {
        /// <summary>
        /// 托管设置在日志中的名称
        /// </summary>
        private const string SourceName = "Claude 托管设置";

        /// <summary>
        /// 接管方式：Claude Code 托管策略
        /// </summary>
        public TakeoverKind Kind
        {
            get { return TakeoverKind.Policy; }
        }

        /// <summary>
        /// 简短名称
        /// </summary>
        public string ShortName
        {
            get { return "托管策略"; }
        }

        /// <summary>
        /// 判断 Claude 托管设置当前是否指向本地代理
        /// </summary>
        public bool IsActive(int port)
        {
            return ProxyEnvJson.PointsToLocalProxy(ProxyEnvJson.Parse(ReadPolicyValue(), SourceName), port);
        }

        /// <summary>
        /// 托管设置的原始字符串（用于记录日志）
        /// </summary>
        public string DescribeCurrentValue()
        {
            return ReadPolicyValue() ?? "（不存在）";
        }

        /// <summary>
        /// 接管 Claude
        /// </summary>
        public void Enable(int port, string noProxy)
        {
            string current = ReadPolicyValue();
            // 第一次接管前备份原值
            if (!File.Exists(AppConstants.RegistryBackupFilePath))
            {
                SaveBackup(current, port);
            }
            Dictionary<string, object> settings = ProxyEnvJson.Parse(current, SourceName) ?? new Dictionary<string, object>();
            ProxyEnvJson.ApplyLocalProxy(settings, port, noProxy);
            WritePolicyValue(ProxyEnvJson.Serialize(settings));
            AppLogger.Info("已接管 Claude（托管策略）：HTTPS_PROXY/HTTP_PROXY=" + ProxyEnvJson.BuildProxyUrl(port) + "，NO_PROXY=" + noProxy);
        }

        /// <summary>
        /// 取消接管：有备份时原样恢复；没有备份时只移除指向本地代理的两项
        /// </summary>
        public void Disable(int port)
        {
            if (File.Exists(AppConstants.RegistryBackupFilePath))
            {
                RestoreBackup();
                return;
            }
            Dictionary<string, object> settings = ProxyEnvJson.Parse(ReadPolicyValue(), SourceName);
            if (!ProxyEnvJson.PointsToLocalProxy(settings, port))
            {
                return;
            }
            // 只移除 HTTPS 代理与 HTTP 代理
            ProxyEnvJson.RemoveKeysIgnoreCase(ProxyEnvJson.GetEnv(settings, false), AppConstants.EnvHttpsProxy, AppConstants.EnvHttpProxy);
            WritePolicyValue(ProxyEnvJson.Serialize(settings));
            AppLogger.Info("已取消接管 Claude（托管策略，没有备份，仅移除了 HTTPS_PROXY/HTTP_PROXY）");
        }

        /// <summary>
        /// 彻底清除：删除 Claude 托管设置和备份，回到从未修改过的状态
        /// </summary>
        public void RemoveAll(int port)
        {
            DeletePolicyValue();
            if (File.Exists(AppConstants.RegistryBackupFilePath))
            {
                File.Delete(AppConstants.RegistryBackupFilePath);
            }
            AppLogger.Info("已彻底清除 Claude 托管设置及备份");
        }

        /// <summary>
        /// 备份原值；若原值已经处于接管状态（例如上次异常退出），备份前先去掉指向本地代理的两项
        /// </summary>
        private static void SaveBackup(string current, int port)
        {
            string valueToSave = current;
            Dictionary<string, object> settings = ProxyEnvJson.Parse(current, SourceName);
            if (ProxyEnvJson.PointsToLocalProxy(settings, port))
            {
                // 只移除 HTTPS 代理与 HTTP 代理
                ProxyEnvJson.RemoveKeysIgnoreCase(ProxyEnvJson.GetEnv(settings, false), AppConstants.EnvHttpsProxy, AppConstants.EnvHttpProxy);
                valueToSave = ProxyEnvJson.Serialize(settings);
            }
            // 托管设置备份文件
            ValueBackupFile.Save(AppConstants.RegistryBackupFilePath, valueToSave);
            AppLogger.Info("已备份 Claude 托管设置原值：" + (valueToSave ?? "（不存在）"));
        }

        /// <summary>
        /// 按备份原样恢复，并删除备份文件
        /// </summary>
        private static void RestoreBackup()
        {
            // 托管设置备份文件
            string content = ValueBackupFile.Load(AppConstants.RegistryBackupFilePath);
            if (content != null)
            {
                WritePolicyValue(content);
            }
            else
            {
                DeletePolicyValue();
            }
            File.Delete(AppConstants.RegistryBackupFilePath);
            AppLogger.Info("已取消接管 Claude（托管策略），托管设置已恢复为：" + (content ?? "（不存在）"));
        }

        /// <summary>
        /// 读取 Claude 托管设置原始字符串；不存在时返回空
        /// </summary>
        private static string ReadPolicyValue()
        {
            // Claude Code 托管设置所在的注册表路径与值名称
            return UserRegistryValue.Read(AppConstants.ClaudePolicyRegistryPath, AppConstants.ClaudePolicyValueName);
        }

        /// <summary>
        /// 写入 Claude 托管设置
        /// </summary>
        private static void WritePolicyValue(string value)
        {
            // Claude Code 托管设置所在的注册表路径与值名称
            UserRegistryValue.Write(AppConstants.ClaudePolicyRegistryPath, AppConstants.ClaudePolicyValueName, value);
        }

        /// <summary>
        /// 删除 Claude 托管设置；键下已无其他内容时一并删除该键
        /// </summary>
        private static void DeletePolicyValue()
        {
            // Claude Code 托管设置所在的注册表路径与值名称
            UserRegistryValue.Delete(AppConstants.ClaudePolicyRegistryPath, AppConstants.ClaudePolicyValueName);
        }
    }
}
