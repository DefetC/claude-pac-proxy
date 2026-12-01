using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClaudePacProxy
{
    /// <summary>
    /// 开机自启（写入当前用户的 Run 注册表项）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class AutoStartManager
    {
        /// <summary>
        /// 是否已设置开机自启（且指向当前程序）
        /// </summary>
        public static bool IsEnabled()
        {
            // 开机自启注册表路径
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppConstants.AutoStartRegistryPath))
            {
                if (key == null)
                {
                    return false;
                }
                // 开机自启注册表值名称
                string value = key.GetValue(AppConstants.AutoStartValueName) as string;
                return value != null && value.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        /// <summary>
        /// 设置或取消开机自启
        /// </summary>
        public static void SetEnabled(bool enabled)
        {
            // 开机自启注册表路径
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppConstants.AutoStartRegistryPath))
            {
                if (enabled)
                {
                    // 开机自启注册表值名称
                    key.SetValue(AppConstants.AutoStartValueName, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
                }
                else
                {
                    // 开机自启注册表值名称
                    key.DeleteValue(AppConstants.AutoStartValueName, false);
                }
            }
            AppLogger.Info(enabled ? "已开启开机自启" : "已关闭开机自启");
        }
    }
}
