namespace ClaudePacProxy
{
    /// <summary>
    /// 打开“编辑脚本地址”窗口的入口，决定保存目标的默认勾选
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/26
    /// </remarks>
    public enum PacUrlDialogEntry
    {
        /// <summary>
        /// 从“Claude 的 PAC 规则”菜单进入：默认只保存到 Claude
        /// </summary>
        Claude,

        /// <summary>
        /// 从“Windows 代理设置”菜单进入：默认只保存到 Windows
        /// </summary>
        Windows,

        /// <summary>
        /// 打开“使用设置脚本”时 Windows 还没有地址：必须保存到 Windows，保存后同时打开“使用设置脚本”
        /// </summary>
        EnableWindowsScript
    }
}
