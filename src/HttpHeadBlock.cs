using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace ClaudePacProxy
{
    /// <summary>
    /// 从数据流中读取到的 HTTP 头部（请求头或响应头），以及头部之后已经读到的多余字节
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class HttpHeadBlock
    {
        /// <summary>
        /// 头部编码：Latin1，按字节原样转换，转发时不会改变任何字节
        /// </summary>
        public static readonly Encoding HeaderEncoding = Encoding.GetEncoding(28591);

        /// <summary>
        /// 回车符
        /// </summary>
        private const byte CarriageReturn = 13;

        /// <summary>
        /// 换行符
        /// </summary>
        private const byte LineFeed = 10;

        /// <summary>
        /// 头部结束标记 \r\n\r\n 的长度
        /// </summary>
        private const int TerminatorLength = 4;

        /// <summary>
        /// 私有构造，只能通过 ReadAsync 创建
        /// </summary>
        private HttpHeadBlock()
        {
        }

        /// <summary>
        /// 读取到的全部字节
        /// </summary>
        public byte[] Buffer { get; private set; }

        /// <summary>
        /// 头部长度（含结束标记）
        /// </summary>
        public int HeaderLength { get; private set; }

        /// <summary>
        /// 读取到的总字节数
        /// </summary>
        public int TotalLength { get; private set; }

        /// <summary>
        /// 头部的各行（不含结束空行）
        /// </summary>
        public string[] Lines { get; private set; }

        /// <summary>
        /// 头部之后已经读到的多余字节数（通常是请求体的开头）
        /// </summary>
        public int ExtraLength
        {
            get { return TotalLength - HeaderLength; }
        }

        /// <summary>
        /// 第一行（请求行或状态行）
        /// </summary>
        public string FirstLine
        {
            get
            {
                if (Lines.Length > 0)
                {
                    return Lines[0];
                }
                return string.Empty;
            }
        }

        /// <summary>
        /// 从数据流读取一个完整的 HTTP 头部；连接关闭或头部过大时返回空
        /// </summary>
        public static async Task<HttpHeadBlock> ReadAsync(Stream stream)
        {
            // 读取请求头时的初始缓冲区大小
            byte[] buffer = new byte[AppConstants.InitialHeaderBufferSize];
            int total = 0;
            while (true)
            {
                if (total == buffer.Length)
                {
                    // 请求头超过上限时放弃
                    if (buffer.Length >= AppConstants.MaxHeaderBytes)
                    {
                        return null;
                    }
                    Array.Resize(ref buffer, Math.Min(buffer.Length * 2, AppConstants.MaxHeaderBytes));
                }
                int read = await stream.ReadAsync(buffer, total, buffer.Length - total);
                if (read <= 0)
                {
                    return null;
                }
                // 结束标记可能跨越两次读取，因此从上次末尾往前 3 个字节开始查找
                int searchFrom = Math.Max(0, total - (TerminatorLength - 1));
                total += read;
                int end = IndexOfTerminator(buffer, searchFrom, total);
                if (end >= 0)
                {
                    return Create(buffer, end + TerminatorLength, total);
                }
            }
        }

        /// <summary>
        /// 查找 \r\n\r\n 的位置
        /// </summary>
        private static int IndexOfTerminator(byte[] buffer, int from, int to)
        {
            for (int i = from; i + TerminatorLength - 1 < to; i++)
            {
                if (buffer[i] == CarriageReturn && buffer[i + 1] == LineFeed && buffer[i + 2] == CarriageReturn && buffer[i + 3] == LineFeed)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// 根据缓冲区创建头部对象
        /// </summary>
        private static HttpHeadBlock Create(byte[] buffer, int headerLength, int total)
        {
            HttpHeadBlock block = new HttpHeadBlock();
            block.Buffer = buffer;
            block.HeaderLength = headerLength;
            block.TotalLength = total;
            string text = HeaderEncoding.GetString(buffer, 0, headerLength - TerminatorLength);
            block.Lines = text.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            return block;
        }
    }
}
