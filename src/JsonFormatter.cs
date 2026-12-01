using System;
using System.Text;

namespace ClaudePacProxy
{
    /// <summary>
    /// 把紧凑的 JSON 格式化为带缩进的形式，方便手工编辑配置文件
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class JsonFormatter
    {
        /// <summary>
        /// 每一级缩进使用的空格
        /// </summary>
        private const string IndentUnit = "  ";

        /// <summary>
        /// 格式化 JSON 字符串
        /// </summary>
        public static string Indent(string json)
        {
            StringBuilder builder = new StringBuilder();
            int level = 0;
            bool inString = false;
            bool escaping = false;
            foreach (char c in json)
            {
                // 字符串内部的字符原样输出，只需跟踪转义与结束引号
                if (inString)
                {
                    builder.Append(c);
                    if (escaping)
                    {
                        escaping = false;
                    }
                    else if (c == '\\')
                    {
                        escaping = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                switch (c)
                {
                    case '"':
                        inString = true;
                        builder.Append(c);
                        break;
                    case '{':
                    case '[':
                        builder.Append(c);
                        level++;
                        AppendNewLine(builder, level);
                        break;
                    case '}':
                    case ']':
                        level--;
                        AppendNewLine(builder, level);
                        builder.Append(c);
                        break;
                    case ',':
                        builder.Append(c);
                        AppendNewLine(builder, level);
                        break;
                    case ':':
                        builder.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(c))
                        {
                            builder.Append(c);
                        }
                        break;
                }
            }
            return builder.ToString();
        }

        /// <summary>
        /// 换行并按层级缩进
        /// </summary>
        private static void AppendNewLine(StringBuilder builder, int level)
        {
            builder.Append(Environment.NewLine);
            for (int i = 0; i < level; i++)
            {
                // 每一级缩进
                builder.Append(IndentUnit);
            }
        }
    }
}
