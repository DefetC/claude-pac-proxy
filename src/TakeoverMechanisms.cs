using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// 三种接管方式的实例清单（按菜单顺序：托管策略、桌面版代理、CLI 设置）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public static class TakeoverMechanisms
    {
        /// <summary>
        /// 全部接管方式
        /// </summary>
        public static readonly IList<ITakeoverMechanism> All = new List<ITakeoverMechanism>
        {
            new ClaudeTakeover(),
            new DesktopEgressTakeover(),
            new CliSettingsTakeover()
        }.AsReadOnly();

        /// <summary>
        /// 按接管方式取实例
        /// </summary>
        public static ITakeoverMechanism Get(TakeoverKind kind)
        {
            foreach (ITakeoverMechanism mechanism in All)
            {
                if (mechanism.Kind == kind)
                {
                    return mechanism;
                }
            }
            throw new ArgumentOutOfRangeException("kind", kind, "未知的接管方式");
        }
    }
}
