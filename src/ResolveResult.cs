using System;
using System.Collections.Generic;

namespace ClaudePacProxy
{
    /// <summary>
    /// 一次路线判定的结果：按顺序尝试的候选路线，以及判定来源
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class ResolveResult
    {
        /// <summary>
        /// 构造判定结果
        /// </summary>
        public ResolveResult(List<ProxyRoute> routes, string source)
        {
            Routes = routes;
            Source = source;
        }

        /// <summary>
        /// 按顺序尝试的候选路线
        /// </summary>
        public List<ProxyRoute> Routes { get; private set; }

        /// <summary>
        /// 判定来源，例如“PAC脚本”“自动检测PAC”“手动代理”
        /// </summary>
        public string Source { get; private set; }

        /// <summary>
        /// 是否因为 PAC 走不通（拿不到、没设置、Windows 未配置代理、没有给出可用路线）才判定为直连；
        /// 开启“PAC 走不通时阻止连接”时，这类结果会被阻止
        /// </summary>
        public bool PacUnavailable
        {
            get { return UnavailableReason != null; }
        }

        /// <summary>
        /// PAC 走不通的原因，例如“PAC不可用”；不是这类结果时为 null
        /// </summary>
        public string UnavailableReason { get; private set; }

        /// <summary>
        /// 创建一个直连结果
        /// </summary>
        public static ResolveResult DirectBecause(string reason)
        {
            List<ProxyRoute> routes = new List<ProxyRoute>();
            routes.Add(ProxyRoute.Direct());
            return new ResolveResult(routes, reason);
        }

        /// <summary>
        /// 创建一个“PAC 走不通”的结果：未开启阻止时按直连处理（来源显示为“原因，直连”），开启时由本地代理阻止
        /// </summary>
        public static ResolveResult PacUnavailableBecause(string reason)
        {
            ResolveResult result = DirectBecause(reason + "，直连");
            result.UnavailableReason = reason;
            return result;
        }

        /// <summary>
        /// 由 PAC 的执行结果创建判定结果：有可用路线时照常返回；
        /// 一条可用路线都没有（PAC 只给了本程序不支持的写法，或结果为空）时按“PAC 走不通”处理，开启阻止时不会悄悄直连
        /// </summary>
        /// <param name="routes">PAC 给出的可用路线，可以为空列表</param>
        /// <param name="source">判定来源，例如“固定PAC”</param>
        /// <param name="detail">没有可用路线时的补充说明，例如被跳过的条目；没有时传 null</param>
        public static ResolveResult FromPacRoutes(List<ProxyRoute> routes, string source, string detail)
        {
            if (routes != null && routes.Count > 0)
            {
                return new ResolveResult(routes, source);
            }
            string reason = source + "没有给出本程序能用的路线";
            if (!string.IsNullOrEmpty(detail))
            {
                reason += "（" + detail + "）";
            }
            return PacUnavailableBecause(reason);
        }

        /// <summary>
        /// 候选路线中是否包含直连
        /// </summary>
        public bool HasDirectRoute()
        {
            foreach (ProxyRoute route in Routes)
            {
                if (route.IsDirect)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 生成便于阅读的描述，例如“PAC脚本 → PROXY host:80”
        /// </summary>
        public string Describe()
        {
            List<string> names = new List<string>();
            foreach (ProxyRoute route in Routes)
            {
                names.Add(route.ToString());
            }
            return Source + " → " + string.Join("; ", names);
        }
    }
}
