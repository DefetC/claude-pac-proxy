namespace ClaudePacProxy
{
    /// <summary>
    /// 接管 Claude 的三种方式（可以同时开启）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public enum TakeoverKind
    {
        /// <summary>
        /// Claude Code 托管策略（HKCU\SOFTWARE\Policies\ClaudeCode 的 Settings）：
        /// 桌面版 Code 会话、独立 CLI、IDE 插件都会读取，优先级最高，不会被用户设置覆盖
        /// </summary>
        Policy,

        /// <summary>
        /// Claude 桌面版代理策略（HKCU\SOFTWARE\Policies\Claude 的 egressProxyUrl）：
        /// 桌面版自身流量（聊天页、Cowork）及其运行的会话都走本地代理，不影响独立 CLI；桌面版启动时读取一次
        /// </summary>
        DesktopEgress,

        /// <summary>
        /// Claude Code 用户设置（settings.json 的 env）：只影响独立 CLI 与 IDE 插件；
        /// 桌面版启动会话时已设置代理变量的，会话忽略这里的值；文件可能被其他工具改动
        /// </summary>
        CliSettings
    }
}
