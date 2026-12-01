using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ClaudePacProxy
{
    /// <summary>
    /// 接管方式三：Claude Code 用户设置。在 settings.json（默认 %USERPROFILE%\.claude\settings.json）的 env 中
    /// 写入 HTTPS_PROXY / HTTP_PROXY / NO_PROXY，只影响独立 CLI 与 IDE 插件：桌面版启动会话时已设置代理变量的，
    /// 会话忽略这里的值。托管策略开启时，CLI 以托管策略为准。
    /// 第一次写入前备份整个文件；撤销时若文件自本程序写入后没有被改过，按原字节还原，
    /// 否则只把这三个变量恢复为原值，其他内容保持现状。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public class CliSettingsTakeover : ITakeoverMechanism
    {
        /// <summary>
        /// 用户设置在日志中的名称
        /// </summary>
        private const string SourceName = "Claude Code 用户设置";

        /// <summary>
        /// 备份文件字段：原文件是否存在
        /// </summary>
        private const string BackupFileExistedKey = "fileExisted";

        /// <summary>
        /// 备份文件字段：原文件内容（Base64，保证按原字节还原）
        /// </summary>
        private const string BackupOriginalKey = "originalBase64";

        /// <summary>
        /// 备份文件字段：本程序最近一次写入后文件内容的 SHA-256，用于判断文件之后是否被改过
        /// </summary>
        private const string BackupWrittenHashKey = "writtenSha256";

        /// <summary>
        /// 写入文件使用的编码（UTF-8 不带 BOM）
        /// </summary>
        private static readonly Encoding FileEncoding = new UTF8Encoding(false);

        /// <summary>
        /// 接管方式：Claude Code 用户设置
        /// </summary>
        public TakeoverKind Kind
        {
            get { return TakeoverKind.CliSettings; }
        }

        /// <summary>
        /// 简短名称
        /// </summary>
        public string ShortName
        {
            get { return "CLI 设置"; }
        }

        /// <summary>
        /// settings.json 的 env 中 HTTPS_PROXY 是否指向本地代理
        /// </summary>
        public bool IsActive(int port)
        {
            return ProxyEnvJson.PointsToLocalProxy(ProxyEnvJson.Parse(ReadText(), SourceName), port);
        }

        /// <summary>
        /// env 中三个代理变量的当前值（用于记录日志，不输出整个文件）
        /// </summary>
        public string DescribeCurrentValue()
        {
            string text = ReadText();
            if (text == null)
            {
                return "（文件不存在）";
            }
            Dictionary<string, object> env = ProxyEnvJson.GetEnv(ProxyEnvJson.Parse(text, SourceName), false);
            List<string> parts = new List<string>();
            foreach (string name in ProxyEnvJson.ProxyEnvNames)
            {
                object value = ProxyEnvJson.FindValueIgnoreCase(env, name);
                parts.Add(name + "=" + (value == null ? "（无）" : value.ToString()));
            }
            return string.Join("，", parts);
        }

        /// <summary>
        /// 写入三个代理变量；第一次写入前备份整个文件。文件不是有效 JSON 时不修改并抛出异常
        /// </summary>
        public void Enable(int port, string noProxy)
        {
            string path = AppConstants.CliSettingsFilePath;
            byte[] originalBytes = File.Exists(path) ? File.ReadAllBytes(path) : null;
            string text = originalBytes == null ? null : DecodeText(originalBytes);
            Dictionary<string, object> settings;
            if (string.IsNullOrWhiteSpace(text))
            {
                settings = new Dictionary<string, object>();
            }
            else
            {
                settings = ProxyEnvJson.Parse(text, SourceName);
                if (settings == null)
                {
                    throw new InvalidDataException(path + " 不是有效的 JSON，未做修改");
                }
            }
            Dictionary<string, object> backup = LoadBackup();
            if (backup == null)
            {
                // 第一次写入：原文件已指向本地代理时（例如上次异常退出）去掉这三个变量后再记录
                byte[] toSave = ProxyEnvJson.PointsToLocalProxy(settings, port) ? BuildWithoutLocalProxy(text, null) : originalBytes;
                backup = CreateBackup(toSave);
            }
            else if (!IsUnchangedSinceWrite(backup, originalBytes))
            {
                // 接管期间文件被其他程序改过（例如重新勾选来恢复）：以当前内容为准重建备份，三个代理变量仍记原值，避免撤销时丢掉别人的修改
                Dictionary<string, object> originalEnv = ProxyEnvJson.GetEnv(ParseOriginal(backup), false);
                backup = CreateBackup(originalBytes == null ? null : BuildWithoutLocalProxy(text, originalEnv));
            }
            ProxyEnvJson.ApplyLocalProxy(settings, port, noProxy);
            byte[] written = FileEncoding.GetBytes(ProxyEnvJson.SerializeReadable(settings));
            WriteAtomically(path, written);
            // 记录本次写入后的内容摘要
            backup[BackupWrittenHashKey] = ComputeHash(written);
            SaveBackup(backup);
            AppLogger.Info("已接管 Claude Code CLI（用户设置）：" + path + " 的 env 中 HTTPS_PROXY/HTTP_PROXY=" + ProxyEnvJson.BuildProxyUrl(port) + "，NO_PROXY=" + noProxy);
        }

        /// <summary>
        /// 撤销：文件自本程序写入后未被改过时按原字节还原；被改过时只恢复三个代理变量；没有备份时只移除指向本地代理的变量
        /// </summary>
        public void Disable(int port)
        {
            string path = AppConstants.CliSettingsFilePath;
            Dictionary<string, object> backup = LoadBackup();
            if (backup == null)
            {
                RemoveLocalProxyKeys(path, port, null);
                return;
            }
            byte[] current = File.Exists(path) ? File.ReadAllBytes(path) : null;
            byte[] original = ReadOriginal(backup);
            if (IsUnchangedSinceWrite(backup, current))
            {
                if (original != null)
                {
                    WriteAtomically(path, original);
                }
                else
                {
                    File.Delete(path);
                }
                AppLogger.Info("已取消接管 Claude Code CLI（用户设置）：" + path + " 已按原内容还原");
            }
            else
            {
                RemoveLocalProxyKeys(path, port, ProxyEnvJson.GetEnv(ParseOriginal(backup), false));
            }
            File.Delete(AppConstants.CliSettingsBackupFilePath);
        }

        /// <summary>
        /// 彻底清除：撤销本程序写入的内容并删除备份
        /// </summary>
        public void RemoveAll(int port)
        {
            Disable(port);
            if (File.Exists(AppConstants.CliSettingsBackupFilePath))
            {
                File.Delete(AppConstants.CliSettingsBackupFilePath);
            }
            AppLogger.Info("已清除 Claude Code 用户设置中本程序写入的内容");
        }

        /// <summary>
        /// 文件被其他程序改过时的撤销：仍指向本地代理才处理，把三个代理变量恢复为原值（原来没有的删除），其他内容保持现状
        /// </summary>
        private static void RemoveLocalProxyKeys(string path, int port, Dictionary<string, object> originalEnv)
        {
            string text = File.Exists(path) ? DecodeText(File.ReadAllBytes(path)) : null;
            Dictionary<string, object> settings = ProxyEnvJson.Parse(text, SourceName);
            if (!ProxyEnvJson.PointsToLocalProxy(settings, port))
            {
                AppLogger.Info("取消接管 Claude Code CLI（用户设置）：" + path + " 已不再指向本地代理，保持现状");
                return;
            }
            RestoreOriginalProxyKeys(settings, originalEnv);
            WriteAtomically(path, FileEncoding.GetBytes(ProxyEnvJson.SerializeReadable(settings)));
            AppLogger.Info("已取消接管 Claude Code CLI（用户设置）：文件在接管期间被改过，只把 " + path + " 中的代理变量恢复为原值");
        }

        /// <summary>
        /// 生成“去掉本程序写入的三个代理变量、恢复其原值”后的文件内容
        /// </summary>
        private static byte[] BuildWithoutLocalProxy(string text, Dictionary<string, object> originalEnv)
        {
            Dictionary<string, object> settings = ProxyEnvJson.Parse(text, SourceName) ?? new Dictionary<string, object>();
            RestoreOriginalProxyKeys(settings, originalEnv);
            return FileEncoding.GetBytes(ProxyEnvJson.SerializeReadable(settings));
        }

        /// <summary>
        /// 把设置中的三个代理变量恢复为原值：先全部移除，原来存在的再写回
        /// </summary>
        private static void RestoreOriginalProxyKeys(Dictionary<string, object> settings, Dictionary<string, object> originalEnv)
        {
            Dictionary<string, object> env = ProxyEnvJson.GetEnv(settings, false);
            if (env == null)
            {
                return;
            }
            ProxyEnvJson.RemoveKeysIgnoreCase(env, ProxyEnvJson.ProxyEnvNames);
            foreach (string name in ProxyEnvJson.ProxyEnvNames)
            {
                object originalValue = ProxyEnvJson.FindValueIgnoreCase(originalEnv, name);
                if (originalValue != null)
                {
                    env[name] = originalValue;
                }
            }
        }

        /// <summary>
        /// 文件内容是否与本程序最近一次写入的完全一致
        /// </summary>
        private static bool IsUnchangedSinceWrite(Dictionary<string, object> backup, byte[] current)
        {
            object writtenHash;
            // 本程序最近一次写入后的内容摘要
            return current != null && backup.TryGetValue(BackupWrittenHashKey, out writtenHash)
                && string.Equals(ComputeHash(current), writtenHash as string, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 解析备份中的原文件内容；原文件不存在或无法解析时返回空
        /// </summary>
        private static Dictionary<string, object> ParseOriginal(Dictionary<string, object> backup)
        {
            byte[] original = ReadOriginal(backup);
            return original == null ? null : ProxyEnvJson.Parse(DecodeText(original), SourceName);
        }

        /// <summary>
        /// 创建备份：记录原文件内容（原文件不存在时为空）
        /// </summary>
        private static Dictionary<string, object> CreateBackup(byte[] toSave)
        {
            Dictionary<string, object> backup = new Dictionary<string, object>();
            // 原文件是否存在
            backup[BackupFileExistedKey] = toSave != null;
            // 原文件内容
            backup[BackupOriginalKey] = toSave == null ? string.Empty : Convert.ToBase64String(toSave);
            AppLogger.Info("已备份 Claude Code 用户设置：" + AppConstants.CliSettingsFilePath + (toSave == null ? "（原文件不存在）" : "（" + toSave.Length + " 字节）"));
            return backup;
        }

        /// <summary>
        /// 从备份中取出原文件内容；原文件不存在时返回空
        /// </summary>
        private static byte[] ReadOriginal(Dictionary<string, object> backup)
        {
            object existed;
            object content;
            // 原文件是否存在
            if (!backup.TryGetValue(BackupFileExistedKey, out existed) || !(existed is bool) || !(bool)existed)
            {
                return null;
            }
            // 原文件内容
            return backup.TryGetValue(BackupOriginalKey, out content) && content != null ? Convert.FromBase64String(content.ToString()) : new byte[0];
        }

        /// <summary>
        /// 读取备份；不存在时返回空
        /// </summary>
        private static Dictionary<string, object> LoadBackup()
        {
            // 用户设置备份文件
            string path = AppConstants.CliSettingsBackupFilePath;
            if (!File.Exists(path))
            {
                return null;
            }
            Dictionary<string, object> backup = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, FileEncoding)) as Dictionary<string, object>;
            if (backup == null)
            {
                throw new InvalidDataException("备份文件内容无效：" + path);
            }
            return backup;
        }

        /// <summary>
        /// 保存备份
        /// </summary>
        private static void SaveBackup(Dictionary<string, object> backup)
        {
            Directory.CreateDirectory(AppConstants.DataDirectory);
            // 用户设置备份文件
            File.WriteAllText(AppConstants.CliSettingsBackupFilePath, JsonFormatter.Indent(new JavaScriptSerializer().Serialize(backup)), FileEncoding);
        }

        /// <summary>
        /// 读取 settings.json 文本；不存在时返回空
        /// </summary>
        private static string ReadText()
        {
            string path = AppConstants.CliSettingsFilePath;
            return File.Exists(path) ? DecodeText(File.ReadAllBytes(path)) : null;
        }

        /// <summary>
        /// 按 UTF-8 解码（自动去掉 BOM）
        /// </summary>
        private static string DecodeText(byte[] bytes)
        {
            using (StreamReader reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
            {
                return reader.ReadToEnd();
            }
        }

        /// <summary>
        /// 先写临时文件再替换，避免写到一半时 Claude 读到不完整的内容
        /// </summary>
        private static void WriteAtomically(string path, byte[] content)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            string temp = path + ".claude-pac-proxy.tmp";
            File.WriteAllBytes(temp, content);
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }

        /// <summary>
        /// 计算 SHA-256 摘要（十六进制）
        /// </summary>
        private static string ComputeHash(byte[] content)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(content)).Replace("-", string.Empty);
            }
        }
    }
}
