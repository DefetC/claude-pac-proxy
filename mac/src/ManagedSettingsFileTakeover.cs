using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// macOS 版接管方式一：Claude Code 托管设置文件
    /// （/Library/Application Support/ClaudeCode/managed-settings.json 中 env 的 HTTPS_PROXY / HTTP_PROXY / NO_PROXY）。
    /// 桌面版 Code 会话、独立 CLI、IDE 插件都会读取，优先级最高。目录属于系统，写入需要管理员权限：
    /// 读取状态不需要权限；开启、关闭由命令行通过 sudo 调用本程序的内部命令完成。
    /// 第一次写入前把原文件（可能来自公司 IT 的配置）备份到同一目录，关闭时按原样恢复，只改 env 下这三项。
    /// 注意：设备上存在 MDM 下发的 Claude Code 托管配置描述文件时，它的优先级更高，本文件不生效。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public class ManagedSettingsFileTakeover : ITakeoverMechanism
    {
        /// <summary>
        /// 托管设置在日志中的名称
        /// </summary>
        private const string SourceName = "Claude Code 托管设置文件";

        /// <summary>
        /// 备份文件字段：原文件是否存在
        /// </summary>
        private const string BackupExistedKey = "existed";

        /// <summary>
        /// 备份文件字段：原文件内容
        /// </summary>
        private const string BackupValueKey = "value";

        /// <summary>
        /// 文件编码（UTF-8 不带 BOM）
        /// </summary>
        private static readonly Encoding FileEncoding = new UTF8Encoding(false);

        /// <summary>
        /// 接管方式：托管策略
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
        /// 当前进程是否有管理员权限（root）
        /// </summary>
        public static bool HasPrivilege
        {
            get { return Environment.IsPrivilegedProcess; }
        }

        /// <summary>
        /// 托管设置的 env 中 HTTPS_PROXY 是否指向本地代理（读取不需要管理员权限）
        /// </summary>
        public bool IsActive(int port)
        {
            return ProxyEnvJson.PointsToLocalProxy(ProxyEnvJson.Parse(ReadFile(), SourceName), port);
        }

        /// <summary>
        /// 托管设置文件的原始内容（用于记录日志）
        /// </summary>
        public string DescribeCurrentValue()
        {
            return ReadFile() ?? "（不存在）";
        }

        /// <summary>
        /// 写入三个代理变量；第一次写入前备份原文件。需要管理员权限
        /// </summary>
        public void Enable(int port, string noProxy)
        {
            RequirePrivilege();
            string current = ReadFile();
            if (!File.Exists(MacConstants.ManagedSettingsBackupFilePath))
            {
                SaveBackup(current, port);
            }
            Dictionary<string, object> settings = ProxyEnvJson.Parse(current, SourceName);
            if (current != null && settings == null)
            {
                throw new InvalidDataException(MacConstants.ManagedSettingsFilePath + " 不是有效的 JSON，未做修改");
            }
            settings = settings ?? new Dictionary<string, object>();
            ProxyEnvJson.ApplyLocalProxy(settings, port, noProxy);
            WriteFile(ProxyEnvJson.SerializeReadable(settings));
            AppLogger.Info("已接管 Claude（托管设置文件）：" + MacConstants.ManagedSettingsFilePath + "，HTTPS_PROXY/HTTP_PROXY=" + ProxyEnvJson.BuildProxyUrl(port) + "，NO_PROXY=" + noProxy);
        }

        /// <summary>
        /// 撤销：有备份时按原样恢复；没有备份时只移除指向本地代理的两项。需要管理员权限
        /// </summary>
        public void Disable(int port)
        {
            RequirePrivilege();
            if (File.Exists(MacConstants.ManagedSettingsBackupFilePath))
            {
                string original = LoadBackup();
                if (original != null)
                {
                    WriteFile(original);
                }
                else if (File.Exists(MacConstants.ManagedSettingsFilePath))
                {
                    File.Delete(MacConstants.ManagedSettingsFilePath);
                }
                File.Delete(MacConstants.ManagedSettingsBackupFilePath);
                AppLogger.Info("已取消接管 Claude（托管设置文件），已恢复为：" + (original ?? "（不存在）"));
                return;
            }
            Dictionary<string, object> settings = ProxyEnvJson.Parse(ReadFile(), SourceName);
            if (!ProxyEnvJson.PointsToLocalProxy(settings, port))
            {
                return;
            }
            // 只移除 HTTPS 代理与 HTTP 代理
            ProxyEnvJson.RemoveKeysIgnoreCase(ProxyEnvJson.GetEnv(settings, false), AppConstants.EnvHttpsProxy, AppConstants.EnvHttpProxy);
            WriteFile(ProxyEnvJson.SerializeReadable(settings));
            AppLogger.Info("已取消接管 Claude（托管设置文件，没有备份，仅移除了 HTTPS_PROXY/HTTP_PROXY）");
        }

        /// <summary>
        /// 彻底清除：撤销本程序写入的内容并删除备份。需要管理员权限
        /// </summary>
        public void RemoveAll(int port)
        {
            Disable(port);
            if (File.Exists(MacConstants.ManagedSettingsBackupFilePath))
            {
                File.Delete(MacConstants.ManagedSettingsBackupFilePath);
            }
        }

        /// <summary>
        /// 没有管理员权限时抛出异常
        /// </summary>
        private static void RequirePrivilege()
        {
            if (!HasPrivilege)
            {
                throw new UnauthorizedAccessException("修改 " + MacConstants.ManagedSettingsFilePath + " 需要管理员权限");
            }
        }

        /// <summary>
        /// 备份原内容；原内容已指向本地代理时（例如上次异常退出），备份前先去掉指向本地代理的两项
        /// </summary>
        private static void SaveBackup(string current, int port)
        {
            string valueToSave = current;
            Dictionary<string, object> settings = ProxyEnvJson.Parse(current, SourceName);
            if (ProxyEnvJson.PointsToLocalProxy(settings, port))
            {
                // 只移除 HTTPS 代理与 HTTP 代理
                ProxyEnvJson.RemoveKeysIgnoreCase(ProxyEnvJson.GetEnv(settings, false), AppConstants.EnvHttpsProxy, AppConstants.EnvHttpProxy);
                valueToSave = ProxyEnvJson.SerializeReadable(settings);
            }
            Dictionary<string, object> backup = new Dictionary<string, object>();
            // 原文件是否存在
            backup[BackupExistedKey] = valueToSave != null;
            // 原文件内容
            backup[BackupValueKey] = valueToSave ?? string.Empty;
            Directory.CreateDirectory(MacConstants.ManagedSettingsDirectory);
            File.WriteAllText(MacConstants.ManagedSettingsBackupFilePath, JsonFormatter.Indent(JsonCodec.Serialize(backup)), FileEncoding);
            AppLogger.Info("已备份 Claude Code 托管设置文件原内容：" + (valueToSave ?? "（不存在）"));
        }

        /// <summary>
        /// 读取备份：返回原内容，原文件不存在时返回 null
        /// </summary>
        private static string LoadBackup()
        {
            Dictionary<string, object> backup = JsonCodec.DeserializeObject(File.ReadAllText(MacConstants.ManagedSettingsBackupFilePath, FileEncoding)) as Dictionary<string, object>;
            if (backup == null)
            {
                throw new InvalidDataException("备份文件内容无效：" + MacConstants.ManagedSettingsBackupFilePath);
            }
            object existed;
            object value;
            // 原文件是否存在
            if (!backup.TryGetValue(BackupExistedKey, out existed) || !(existed is bool) || !(bool)existed)
            {
                return null;
            }
            // 原文件内容
            return backup.TryGetValue(BackupValueKey, out value) && value != null ? value.ToString() : string.Empty;
        }

        /// <summary>
        /// 读取托管设置文件；不存在或无法读取时返回 null
        /// </summary>
        private static string ReadFile()
        {
            string path = MacConstants.ManagedSettingsFilePath;
            try
            {
                return File.Exists(path) ? File.ReadAllText(path, FileEncoding) : null;
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取托管设置文件失败：" + path, ex);
                return null;
            }
        }

        /// <summary>
        /// 写入托管设置文件：先写临时文件再替换，权限为所有人可读、仅 root 可写
        /// </summary>
        private static void WriteFile(string content)
        {
            Directory.CreateDirectory(MacConstants.ManagedSettingsDirectory);
            string path = MacConstants.ManagedSettingsFilePath;
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, FileEncoding);
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            File.Move(temp, path, true);
        }
    }
}
