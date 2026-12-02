using System;

namespace ClaudePacProxy
{
    /// <summary>
    /// 终端输出与输入的小工具：成功、警告、错误三种提示（终端支持时带颜色），询问是否继续、读取一行输入
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class ConsoleUi
    {
        /// <summary>
        /// ANSI 颜色：绿色
        /// </summary>
        private const string Green = "\u001b[32m";

        /// <summary>
        /// ANSI 颜色：黄色
        /// </summary>
        private const string Yellow = "\u001b[33m";

        /// <summary>
        /// ANSI 颜色：红色
        /// </summary>
        private const string Red = "\u001b[31m";

        /// <summary>
        /// ANSI 颜色：灰色
        /// </summary>
        private const string Gray = "\u001b[90m";

        /// <summary>
        /// ANSI 颜色：恢复默认
        /// </summary>
        private const string Reset = "\u001b[0m";

        /// <summary>
        /// 分隔线
        /// </summary>
        public const string Separator = "────────────────────────────────────────────";

        /// <summary>
        /// 是否使用颜色（输出到终端且未设置 NO_COLOR 时）
        /// </summary>
        private static bool UseColor
        {
            get { return !Console.IsOutputRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")); }
        }

        /// <summary>
        /// 是否可以和用户交互（标准输入来自终端）
        /// </summary>
        public static bool IsInteractive
        {
            get { return !Console.IsInputRedirected; }
        }

        /// <summary>
        /// 输出成功提示
        /// </summary>
        public static void Ok(string message)
        {
            WriteColored(Green, "✔ " + message);
        }

        /// <summary>
        /// 输出警告提示
        /// </summary>
        public static void Warn(string message)
        {
            WriteColored(Yellow, "! " + message);
        }

        /// <summary>
        /// 输出错误提示（写到标准错误）
        /// </summary>
        public static void Error(string message)
        {
            if (UseColor)
            {
                Console.Error.WriteLine(Red + "✘ " + message + Reset);
            }
            else
            {
                Console.Error.WriteLine("✘ " + message);
            }
        }

        /// <summary>
        /// 输出次要说明（灰色）
        /// </summary>
        public static void Hint(string message)
        {
            WriteColored(Gray, "  " + message);
        }

        /// <summary>
        /// 询问是否继续；不能交互时返回默认值
        /// </summary>
        public static bool Confirm(string question, bool defaultYes)
        {
            if (!IsInteractive)
            {
                return defaultYes;
            }
            Console.Write(question + (defaultYes ? " [Y/n] " : " [y/N] "));
            string answer = (Console.ReadLine() ?? string.Empty).Trim().ToLowerInvariant();
            if (answer.Length == 0)
            {
                return defaultYes;
            }
            return answer == "y" || answer == "yes" || answer == "是";
        }

        /// <summary>
        /// 显示提示并读取一行输入；不能交互或输入结束时返回 null
        /// </summary>
        public static string Prompt(string question)
        {
            if (!IsInteractive)
            {
                return null;
            }
            Console.Write(question);
            string line = Console.ReadLine();
            return line == null ? null : line.Trim();
        }

        /// <summary>
        /// 用指定颜色输出一行
        /// </summary>
        private static void WriteColored(string color, string message)
        {
            Console.WriteLine(UseColor ? color + message + Reset : message);
        }
    }
}
