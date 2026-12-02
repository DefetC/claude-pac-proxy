namespace ClaudePacProxy
{
    /// <summary>
    /// 路线判定器：为一个请求地址给出按顺序尝试的候选路线（Windows 用 WinHTTP 执行 PAC，macOS 用 CFNetwork）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public interface IRouteResolver
    {
        /// <summary>
        /// 为指定地址判定路线
        /// </summary>
        /// <param name="url">交给 PAC 判定的完整地址，例如 https://api.anthropic.com/</param>
        /// <param name="host">目标主机名</param>
        ResolveResult Resolve(string url, string host);
    }
}
