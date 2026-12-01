using Microsoft.Win32;

namespace ClaudePacProxy
{
    /// <summary>
    /// 读写 HKCU 下的字符串注册表值；删除最后一个值时一并删除空的键
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public static class UserRegistryValue
    {
        /// <summary>
        /// 读取字符串值；键或值不存在时返回空
        /// </summary>
        public static string Read(string keyPath, string valueName)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                if (key == null)
                {
                    return null;
                }
                return key.GetValue(valueName) as string;
            }
        }

        /// <summary>
        /// 写入字符串值（键不存在时创建）
        /// </summary>
        public static void Write(string keyPath, string valueName, string value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                key.SetValue(valueName, value, RegistryValueKind.String);
            }
        }

        /// <summary>
        /// 删除值；键下已无其他内容时一并删除该键
        /// </summary>
        public static void Delete(string keyPath, string valueName)
        {
            bool keyEmpty;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath, true))
            {
                if (key == null)
                {
                    return;
                }
                key.DeleteValue(valueName, false);
                keyEmpty = key.ValueCount == 0 && key.SubKeyCount == 0;
            }
            if (keyEmpty)
            {
                Registry.CurrentUser.DeleteSubKey(keyPath, false);
            }
        }

        /// <summary>
        /// HKLM 下指定键是否直接含有任何值（用于判断机器级策略是否存在）
        /// </summary>
        public static bool MachineKeyHasValues(string keyPath)
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(keyPath))
            {
                return key != null && key.ValueCount > 0;
            }
        }
    }
}
