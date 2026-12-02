using System;
using System.Collections.Generic;
using System.Threading;

namespace ClaudePacProxy
{
    /// <summary>
    /// 记录“PAC 走不通时阻止连接”的阻止情况，并控制提醒频率：
    /// 一段持续阻止期间，第一次立即提醒；之后至少间隔规定分钟数才再提醒一次（汇总这段时间的条数和地址）；
    /// 经上游代理成功建立连接、且最近一段时间没有阻止，视为已恢复，下次再被阻止时重新立即提醒；
    /// 任意两次提醒之间另有一个较短的最小间隔兜底。
    /// 记录方法由本地代理的后台线程调用，取提醒的方法由托盘定时器在界面线程调用。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/27
    /// </remarks>
    public class BlockMonitor
    {
        /// <summary>
        /// 保护以下状态的锁
        /// </summary>
        private readonly object stateLock = new object();

        /// <summary>
        /// 尚未提醒的被阻止目标地址（按首次出现的顺序，不区分大小写去重）
        /// </summary>
        private readonly List<string> pendingHosts = new List<string>();

        /// <summary>
        /// 累计阻止次数
        /// </summary>
        private long totalBlocked;

        /// <summary>
        /// 尚未提醒的阻止次数
        /// </summary>
        private int pendingCount;

        /// <summary>
        /// 尚未提醒的阻止中，第一次发生的时间
        /// </summary>
        private DateTime firstPendingAt = DateTime.MinValue;

        /// <summary>
        /// 最近一次阻止的原因
        /// </summary>
        private string lastReason;

        /// <summary>
        /// 最近一次阻止的时间
        /// </summary>
        private DateTime lastBlockedAt = DateTime.MinValue;

        /// <summary>
        /// 本段持续阻止期间是否已经提醒过
        /// </summary>
        private bool alertedInEpisode;

        /// <summary>
        /// 最近一次提醒的时间
        /// </summary>
        private DateTime lastAlertAt = DateTime.MinValue;

        /// <summary>
        /// 提醒正文末尾的排查建议（Windows 版可点击通知打开日志，macOS 版提示用命令查看日志）
        /// </summary>
        private readonly string alertHint;

        /// <summary>
        /// 使用默认排查建议构造
        /// </summary>
        public BlockMonitor()
            : this(AppConstants.BlockAlertHint)
        {
        }

        /// <summary>
        /// 使用指定的排查建议构造
        /// </summary>
        public BlockMonitor(string alertHint)
        {
            this.alertHint = alertHint;
        }
        /// <summary>
        /// 累计阻止次数
        /// </summary>
        public long TotalBlocked
        {
            get { return Interlocked.Read(ref totalBlocked); }
        }

        /// <summary>
        /// 记录一次阻止
        /// </summary>
        public void RecordBlocked(string host, string reason)
        {
            Interlocked.Increment(ref totalBlocked);
            lock (stateLock)
            {
                DateTime now = DateTime.Now;
                if (pendingCount == 0)
                {
                    firstPendingAt = now;
                }
                pendingCount++;
                lastReason = reason;
                lastBlockedAt = now;
                if (!string.IsNullOrEmpty(host) && !pendingHosts.Exists(item => string.Equals(item, host, StringComparison.OrdinalIgnoreCase)))
                {
                    pendingHosts.Add(host);
                }
            }
        }

        /// <summary>
        /// 记录经上游代理成功建立了连接：结束本段持续阻止，丢弃还没来得及提醒的记录，下次被阻止时重新立即提醒
        /// </summary>
        public void RecordRecovered()
        {
            lock (stateLock)
            {
                if (!alertedInEpisode && pendingCount == 0)
                {
                    return;
                }
                // 最近仍有阻止时不算恢复：部分代理正常、部分代理不通时，避免“成功一次就重置”导致反复提醒
                if (lastBlockedAt > DateTime.Now.AddSeconds(-AppConstants.BlockRecentWindowSeconds))
                {
                    return;
                }
                alertedInEpisode = false;
                ClearPending();
            }
            AppLogger.Info("经 PAC 代理的连接已恢复，之后再被阻止时会重新提醒");
        }

        /// <summary>
        /// 最近若干秒内是否有连接被阻止
        /// </summary>
        public bool HasRecentBlock(int seconds)
        {
            lock (stateLock)
            {
                return lastBlockedAt > DateTime.Now.AddSeconds(-seconds);
            }
        }

        /// <summary>
        /// 取出一条到期的提醒：没有未提醒的阻止，或距上次提醒不足规定间隔时返回 false
        /// </summary>
        public bool TryTakeAlert(out string title, out string text)
        {
            title = null;
            text = null;
            lock (stateLock)
            {
                if (pendingCount == 0)
                {
                    return false;
                }
                DateTime now = DateTime.Now;
                // 阻止提醒的最短间隔
                if (alertedInEpisode && now < lastAlertAt.AddMinutes(AppConstants.BlockAlertIntervalMinutes))
                {
                    return false;
                }
                // 任意两次提醒之间的最短间隔（恢复后重新开始的一段也受此限制）
                if (now < lastAlertAt.AddSeconds(AppConstants.BlockAlertMinGapSeconds))
                {
                    return false;
                }
                title = alertedInEpisode ? "仍在阻止 Claude 的连接" : "已阻止 Claude 的连接";
                text = BuildAlertText(now);
                alertedInEpisode = true;
                lastAlertAt = now;
                ClearPending();
                return true;
            }
        }

        /// <summary>
        /// 生成提醒正文（调用方已持有锁）：只有一次阻止时写明地址和原因；多次时汇总条数和地址
        /// </summary>
        private string BuildAlertText(DateTime now)
        {
            string summary;
            if (pendingCount == 1)
            {
                summary = (pendingHosts.Count > 0 ? pendingHosts[0] : "目标地址") + "：" + lastReason + "。";
            }
            else
            {
                int minutes = Math.Max(1, (int)Math.Ceiling((now - firstPendingAt).TotalMinutes));
                summary = "近 " + minutes + " 分钟阻止了 " + pendingCount + " 个连接，涉及 " + DescribeHosts() + "。最近原因：" + lastReason + "。";
            }
            // 阻止提醒中的排查建议
            return summary + alertHint;
        }

        /// <summary>
        /// 列出被阻止的地址（调用方已持有锁），超过上限时只列前几个并注明总数
        /// </summary>
        private string DescribeHosts()
        {
            // 阻止提醒中最多列出的目标地址个数
            int shown = Math.Min(pendingHosts.Count, AppConstants.BlockAlertMaxHosts);
            string names = string.Join("、", pendingHosts.GetRange(0, shown));
            if (pendingHosts.Count > shown)
            {
                return names + " 等 " + pendingHosts.Count + " 个地址";
            }
            return names;
        }

        /// <summary>
        /// 清空尚未提醒的记录（调用方已持有锁）
        /// </summary>
        private void ClearPending()
        {
            pendingCount = 0;
            pendingHosts.Clear();
            firstPendingAt = DateTime.MinValue;
        }
    }
}
