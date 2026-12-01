using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// “编辑脚本地址”窗口的打开参数：预填地址、下拉记录、两个保存目标的当前地址与默认勾选
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/26
    /// </remarks>
    public class PacUrlDialogOptions
    {
        /// <summary>
        /// 输入框中预先填入的地址
        /// </summary>
        public string InitialUrl { get; set; }

        /// <summary>
        /// 地址记录（最近使用的在前），作为下拉选项
        /// </summary>
        public IEnumerable<string> History { get; set; }

        /// <summary>
        /// 打开窗口时状态区显示的提示，可为空
        /// </summary>
        public string Hint { get; set; }

        /// <summary>
        /// Claude 当前的固定脚本地址（未设置时为 null）
        /// </summary>
        public string ClaudeCurrentUrl { get; set; }

        /// <summary>
        /// Claude 当前是否跟随 Windows 代理设置（此时 Claude 的固定地址暂不使用）
        /// </summary>
        public bool ClaudeFollowsWindows { get; set; }

        /// <summary>
        /// 默认是否勾选“保存到 Claude”
        /// </summary>
        public bool SaveToClaude { get; set; }

        /// <summary>
        /// Windows 当前的脚本地址（未填写时为 null）
        /// </summary>
        public string WindowsCurrentUrl { get; set; }

        /// <summary>
        /// 默认是否勾选“保存到 Windows”
        /// </summary>
        public bool SaveToWindows { get; set; }

        /// <summary>
        /// 是否必须保存到 Windows（勾选且不可取消，用于打开“使用设置脚本”前补填地址）
        /// </summary>
        public bool WindowsRequired { get; set; }
    }
}
