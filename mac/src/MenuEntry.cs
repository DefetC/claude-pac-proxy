using System;

namespace ClaudePacProxy
{
    /// <summary>
    /// 交互菜单中的一项：显示文字、选择后执行的操作、是否开始新的一组（组之间空一行）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public class MenuEntry
    {
        /// <summary>
        /// 构造菜单项
        /// </summary>
        public MenuEntry(string text, Action action, bool groupStart)
        {
            Text = text;
            Action = action;
            GroupStart = groupStart;
        }

        /// <summary>
        /// 显示文字
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// 选择后执行的操作
        /// </summary>
        public Action Action { get; }

        /// <summary>
        /// 是否开始新的一组
        /// </summary>
        public bool GroupStart { get; }
    }
}
