using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ClaudePacProxy
{
    /// <summary>
    /// 单个设置值的备份文件：记录原值是否存在以及原值内容，格式为 {"existed": true, "value": "..."}
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public static class ValueBackupFile
    {
        /// <summary>
        /// 备份文件字段：原值是否存在
        /// </summary>
        private const string ExistedKey = "existed";

        /// <summary>
        /// 备份文件字段：原值内容
        /// </summary>
        private const string ValueKey = "value";

        /// <summary>
        /// 文件编码（UTF-8 不带 BOM）
        /// </summary>
        private static readonly Encoding FileEncoding = new UTF8Encoding(false);

        /// <summary>
        /// 写入备份
        /// </summary>
        public static void Save(string path, string value)
        {
            Dictionary<string, object> backup = new Dictionary<string, object>();
            // 原值是否存在
            backup[ExistedKey] = value != null;
            // 原值内容
            backup[ValueKey] = value ?? string.Empty;
            Directory.CreateDirectory(AppConstants.DataDirectory);
            File.WriteAllText(path, JsonFormatter.Indent(new JavaScriptSerializer().Serialize(backup)), FileEncoding);
        }

        /// <summary>
        /// 读取备份：返回原值（原值不存在时为 null）；备份文件内容无效时抛出异常
        /// </summary>
        public static string Load(string path)
        {
            string json = File.ReadAllText(path, FileEncoding);
            Dictionary<string, object> backup = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (backup == null)
            {
                throw new InvalidDataException("备份文件内容无效：" + path);
            }
            object existedValue;
            object contentValue;
            // 原值是否存在
            bool existed = backup.TryGetValue(ExistedKey, out existedValue) && existedValue is bool && (bool)existedValue;
            if (!existed)
            {
                return null;
            }
            // 原值内容
            return backup.TryGetValue(ValueKey, out contentValue) && contentValue != null ? contentValue.ToString() : string.Empty;
        }
    }
}
