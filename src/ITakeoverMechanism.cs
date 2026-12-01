namespace ClaudePacProxy
{
    /// <summary>
    /// 一种接管 Claude 的方式：把 Claude 的代理指向本地代理，或撤销
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public interface ITakeoverMechanism
    {
        /// <summary>
        /// 接管方式
        /// </summary>
        TakeoverKind Kind { get; }

        /// <summary>
        /// 简短名称，用于状态行和日志，例如“托管策略”
        /// </summary>
        string ShortName { get; }

        /// <summary>
        /// 当前是否指向本地代理
        /// </summary>
        bool IsActive(int port);

        /// <summary>
        /// 开启：第一次开启前备份原值，再写入指向本地代理的设置
        /// </summary>
        void Enable(int port, string noProxy);

        /// <summary>
        /// 撤销：有备份时恢复原值，没有备份时只移除指向本地代理的设置
        /// </summary>
        void Disable(int port);

        /// <summary>
        /// 彻底清除本程序写入的内容及备份（用于“恢复默认”）
        /// </summary>
        void RemoveAll(int port);

        /// <summary>
        /// 当前设置的原始内容（用于记录日志）；不存在时返回“（不存在）”
        /// </summary>
        string DescribeCurrentValue();
    }
}
