using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// 绘制托盘图标：彩色圆形 + 白色字母 P，不依赖图标文件
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class TrayIconFactory
    {
        /// <summary>
        /// 图标边长（像素）
        /// </summary>
        private const int IconSize = 32;

        /// <summary>
        /// 图标中的字母
        /// </summary>
        private const string IconLetter = "P";

        /// <summary>
        /// 字母字号（像素）
        /// </summary>
        private const float LetterSize = 20f;

        /// <summary>
        /// 状态颜色：已接管且正常（绿色）
        /// </summary>
        public static readonly Color ActiveColor = Color.FromArgb(46, 158, 68);

        /// <summary>
        /// 状态颜色：未接管（灰色）
        /// </summary>
        public static readonly Color InactiveColor = Color.FromArgb(138, 138, 138);

        /// <summary>
        /// 状态颜色：已接管但有异常（黄色）
        /// </summary>
        public static readonly Color WarningColor = Color.FromArgb(224, 161, 0);

        /// <summary>
        /// 状态颜色：本地代理未运行（红色）
        /// </summary>
        public static readonly Color ErrorColor = Color.FromArgb(217, 48, 37);

        /// <summary>
        /// 生成指定颜色的状态图标
        /// </summary>
        public static Icon Create(Color color)
        {
            using (Bitmap bitmap = new Bitmap(IconSize, IconSize))
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    graphics.Clear(Color.Transparent);
                    using (SolidBrush brush = new SolidBrush(color))
                    {
                        graphics.FillEllipse(brush, 1, 1, IconSize - 2, IconSize - 2);
                    }
                    using (Font font = new Font("Segoe UI", LetterSize, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        using (StringFormat format = new StringFormat())
                        {
                            format.Alignment = StringAlignment.Center;
                            format.LineAlignment = StringAlignment.Center;
                            graphics.DrawString(IconLetter, font, Brushes.White, new RectangleF(0, 0, IconSize, IconSize), format);
                        }
                    }
                }
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    // 复制一份由 .NET 管理的图标，随后销毁原始句柄，避免句柄泄漏
                    using (Icon temporary = Icon.FromHandle(handle))
                    {
                        return (Icon)temporary.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(handle);
                }
            }
        }
    }
}
