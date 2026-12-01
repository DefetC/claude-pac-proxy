using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ClaudePacProxy
{
    /// <summary>
    /// 配置文件的读取与保存
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class AppConfigStore
    {
        /// <summary>
        /// 配置文件编码（UTF-8 不带 BOM）
        /// </summary>
        private static readonly Encoding FileEncoding = new UTF8Encoding(false);

        /// <summary>
        /// 读取配置；文件不存在时写入默认配置；文件损坏时使用默认配置但不覆盖原文件
        /// </summary>
        public static AppConfig Load()
        {
            string path = AppConstants.ConfigFilePath;
            if (!File.Exists(path))
            {
                AppConfig defaults = AppConfig.CreateDefault();
                Save(defaults);
                return defaults;
            }
            try
            {
                string json = File.ReadAllText(path, FileEncoding);
                AppConfig config = new JavaScriptSerializer().Deserialize<AppConfig>(json);
                if (config != null)
                {
                    config.Normalize();
                    return config;
                }
                AppLogger.Warn("配置文件内容为空，使用默认配置：" + path);
            }
            catch (Exception ex)
            {
                AppLogger.Error("读取配置文件失败，本次使用默认配置（原文件保持不变）：" + path, ex);
            }
            return AppConfig.CreateDefault();
        }

        /// <summary>
        /// 保存配置（格式化为便于手工编辑的 JSON）
        /// </summary>
        public static void Save(AppConfig config)
        {
            try
            {
                Directory.CreateDirectory(AppConstants.DataDirectory);
                string json = JsonFormatter.Indent(new JavaScriptSerializer().Serialize(config));
                File.WriteAllText(AppConstants.ConfigFilePath, json, FileEncoding);
            }
            catch (Exception ex)
            {
                AppLogger.Error("保存配置文件失败：" + AppConstants.ConfigFilePath, ex);
            }
        }
    }
}
