using System;

namespace ClaudePacProxy
{
    /// <summary>
    /// Windows 代理设置的快照（对应“设置 → 网络和 Internet → 代理”页面）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class SystemProxyConfig
    {
        /// <summary>
        /// 是否打开“使用代理服务器”（手动代理）
        /// </summary>
        public bool UseManualProxy { get; set; }

        /// <summary>
        /// 是否打开“使用设置脚本”（PAC）
        /// </summary>
        public bool UseScript { get; set; }

        /// <summary>
        /// 是否打开“自动检测设置”（WPAD）
        /// </summary>
        public bool AutoDetect { get; set; }

        /// <summary>
        /// PAC 脚本地址
        /// </summary>
        public string ScriptUrl { get; set; }

        /// <summary>
        /// 手动代理服务器，例如 host:port 或 http=host:port;https=host:port
        /// </summary>
        public string ManualProxyServer { get; set; }

        /// <summary>
        /// 手动代理的例外列表，以分号分隔
        /// </summary>
        public string ManualBypass { get; set; }

        /// <summary>
        /// 计算特征值，用于判断设置是否发生变化
        /// </summary>
        public string Signature()
        {
            return string.Join("|", new string[]
            {
                UseManualProxy ? "1" : "0",
                UseScript ? "1" : "0",
                AutoDetect ? "1" : "0",
                ScriptUrl ?? string.Empty,
                ManualProxyServer ?? string.Empty,
                ManualBypass ?? string.Empty
            });
        }

        /// <summary>
        /// 生成便于阅读的描述
        /// </summary>
        public string Describe()
        {
            return "设置脚本=" + OnOff(UseScript) + "（" + (ScriptUrl ?? string.Empty) + "）"
                + "，自动检测=" + OnOff(AutoDetect)
                + "，手动代理=" + OnOff(UseManualProxy) + "（" + (ManualProxyServer ?? string.Empty) + "）";
        }

        /// <summary>
        /// 把布尔值转换为“开/关”
        /// </summary>
        private static string OnOff(bool value)
        {
            return value ? "开" : "关";
        }
    }
}
