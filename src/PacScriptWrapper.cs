namespace ClaudePacProxy
{
    /// <summary>
    /// 在 PAC 脚本末尾追加一段包装代码，把返回结果中的 SOCKS4、SOCKS5 写法改成系统 PAC 引擎认得的 SOCKS 写法。
    /// 原因：macOS 的 CFNetwork 与较新 Windows 的 WinHTTP 都只认得“SOCKS host:port”，会悄悄丢掉“SOCKS5 host:port”“SOCKS4 host:port”。
    /// 本程序对 SOCKS 代理一律按 SOCKS5 协议连接，所以改写后不影响实际连接方式。
    /// 包装只改返回值，不改原脚本的判断逻辑；原脚本定义了 FindProxyForURLEx（Windows 的 IPv6 扩展）时一并包装。
    /// 包装代码只用最基本的 JavaScript 语法，JavaScriptCore 与 JScript 都能执行。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class PacScriptWrapper
    {
        /// <summary>
        /// 追加在 PAC 脚本末尾的包装代码：
        /// 把每个条目开头的 SOCKS4、SOCKS5（不区分大小写）改成 SOCKS，其余条目原样保留，例如
        /// “SOCKS5 127.0.0.1:1080; PROXY a:3128; DIRECT” → “SOCKS 127.0.0.1:1080; PROXY a:3128; DIRECT”
        /// </summary>
        private const string WrapperScript = "\n"
            + "// ---- claude-pac-proxy：把 SOCKS4、SOCKS5 写法改成系统 PAC 引擎认得的 SOCKS 写法 ----\n"
            + "function __claudePacProxyNormalize(result) {\n"
            + "  if (typeof result != \"string\") { return result; }\n"
            + "  return result.replace(/(^|;)(\\s*)SOCKS[45](\\s)/gi, \"$1$2SOCKS$3\");\n"
            + "}\n"
            + "if (typeof FindProxyForURL == \"function\") {\n"
            + "  var __claudePacProxyOriginal = FindProxyForURL;\n"
            + "  FindProxyForURL = function (url, host) { return __claudePacProxyNormalize(__claudePacProxyOriginal(url, host)); };\n"
            + "}\n"
            + "if (typeof FindProxyForURLEx == \"function\") {\n"
            + "  var __claudePacProxyOriginalEx = FindProxyForURLEx;\n"
            + "  FindProxyForURLEx = function (url, host) { return __claudePacProxyNormalize(__claudePacProxyOriginalEx(url, host)); };\n"
            + "}\n";

        /// <summary>
        /// 返回追加了包装代码的脚本；脚本为空时原样返回
        /// </summary>
        public static string Wrap(string script)
        {
            if (string.IsNullOrEmpty(script))
            {
                return script;
            }
            return script + WrapperScript;
        }
    }
}
