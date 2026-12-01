using System;
using System.Threading.Tasks;

namespace ClaudePacProxy
{
    /// <summary>
    /// 异步任务辅助方法
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class TaskHelper
    {
        /// <summary>
        /// 观察任务中的异常，避免出现“未观察的任务异常”。
        /// 用于连接被对端关闭、超时后被放弃等预期情况，这些情况已在调用方按结果处理。
        /// </summary>
        public static void ObserveFault(Task task)
        {
            task.ContinueWith(ReadException, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        }

        /// <summary>
        /// 读取一次任务的异常属性，使其被标记为已观察
        /// </summary>
        private static void ReadException(Task task)
        {
            GC.KeepAlive(task.Exception);
        }
    }
}
