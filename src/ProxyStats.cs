using System;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 代理运行统计：连接数、失败数、最近一次失败
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class ProxyStats
    {
        /// <summary>
        /// 保护最近失败信息的锁
        /// </summary>
        private readonly object failureLock = new object();

        /// <summary>
        /// 累计连接数
        /// </summary>
        private long totalConnections;

        /// <summary>
        /// 累计失败数（上游全部连不上）
        /// </summary>
        private long failedConnections;

        /// <summary>
        /// 当前活动连接数
        /// </summary>
        private int activeConnections;

        /// <summary>
        /// 最近一次失败的描述
        /// </summary>
        private string lastFailure;

        /// <summary>
        /// 最近一次失败的时间
        /// </summary>
        private DateTime lastFailureAt = DateTime.MinValue;

        /// <summary>
        /// 累计连接数
        /// </summary>
        public long TotalConnections
        {
            get { return Interlocked.Read(ref totalConnections); }
        }

        /// <summary>
        /// 累计失败数
        /// </summary>
        public long FailedConnections
        {
            get { return Interlocked.Read(ref failedConnections); }
        }

        /// <summary>
        /// 当前活动连接数
        /// </summary>
        public int ActiveConnections
        {
            get { return Thread.VolatileRead(ref activeConnections); }
        }

        /// <summary>
        /// 最近一次失败的描述
        /// </summary>
        public string LastFailure
        {
            get
            {
                lock (failureLock)
                {
                    return lastFailure;
                }
            }
        }

        /// <summary>
        /// 记录新连接
        /// </summary>
        public void ConnectionOpened()
        {
            Interlocked.Increment(ref totalConnections);
            Interlocked.Increment(ref activeConnections);
        }

        /// <summary>
        /// 记录连接结束
        /// </summary>
        public void ConnectionClosed()
        {
            Interlocked.Decrement(ref activeConnections);
        }

        /// <summary>
        /// 记录一次失败
        /// </summary>
        public void RecordFailure(string description)
        {
            Interlocked.Increment(ref failedConnections);
            lock (failureLock)
            {
                lastFailure = description;
                lastFailureAt = DateTime.Now;
            }
        }

        /// <summary>
        /// 最近若干秒内是否出现过失败
        /// </summary>
        public bool HasRecentFailure(int seconds)
        {
            lock (failureLock)
            {
                return lastFailureAt > DateTime.Now.AddSeconds(-seconds);
            }
        }
    }
}
