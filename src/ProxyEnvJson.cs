using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ClaudePacProxy
{
    /// <summary>
    /// Claude Code 设置 JSON（托管策略或 settings.json）中 env 代理变量的读写工具：
    /// 解析、序列化、查找 env 节点、写入或判断指向本地代理的 HTTPS_PROXY / HTTP_PROXY / NO_PROXY
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/01
    /// </remarks>
    public static class ProxyEnvJson
    {
        /// <summary>
        /// JavaScriptSerializer 会把 &amp; &lt; &gt; ' 转成 \uXXXX；匹配前面有偶数个反斜杠的这类转义，用于还原成原字符
        /// </summary>
        private static readonly Regex HtmlSafeEscape = new Regex(@"(?<!\\)((?:\\\\)*)\\u00(26|3[cCeE]|27)", RegexOptions.Compiled);

        /// <summary>
        /// 本程序写入的三个代理变量名
        /// </summary>
        public static readonly string[] ProxyEnvNames = new string[]
        {
            // HTTPS 代理
            AppConstants.EnvHttpsProxy,
            // HTTP 代理
            AppConstants.EnvHttpProxy,
            // 不走代理的地址
            AppConstants.EnvNoProxy
        };

        /// <summary>
        /// 生成本地代理地址，例如 http://127.0.0.1:18080
        /// </summary>
        public static string BuildProxyUrl(int port)
        {
            // 本地监听地址
            return "http://" + AppConstants.ListenAddress + ":" + port;
        }

        /// <summary>
        /// 判断一个代理地址是否指向本地代理（忽略末尾斜杠与大小写）
        /// </summary>
        public static bool IsLocalProxyUrl(object value, int port)
        {
            if (value == null)
            {
                return false;
            }
            return string.Equals(value.ToString().Trim().TrimEnd('/'), BuildProxyUrl(port), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 解析设置 JSON；为空或格式错误时返回空（格式错误会记录日志）
        /// </summary>
        public static Dictionary<string, object> Parse(string json, string sourceName)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            try
            {
                return new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            }
            catch (Exception ex)
            {
                AppLogger.Error("解析" + sourceName + "失败，内容：" + json, ex);
                return null;
            }
        }

        /// <summary>
        /// 序列化为紧凑 JSON
        /// </summary>
        public static string Serialize(Dictionary<string, object> settings)
        {
            return new JavaScriptSerializer().Serialize(settings);
        }

        /// <summary>
        /// 序列化为带缩进、便于手工阅读的 JSON，并把 &amp; &lt; &gt; ' 的 \uXXXX 转义还原成原字符
        /// </summary>
        public static string SerializeReadable(Dictionary<string, object> settings)
        {
            string json = JsonFormatter.Indent(Serialize(settings));
            return HtmlSafeEscape.Replace(json, match => match.Groups[1].Value + (char)Convert.ToInt32(match.Groups[2].Value, 16));
        }

        /// <summary>
        /// 获取 env 节点；需要时创建
        /// </summary>
        public static Dictionary<string, object> GetEnv(Dictionary<string, object> settings, bool createIfMissing)
        {
            if (settings == null)
            {
                return null;
            }
            object envValue;
            // 设置中环境变量节点的名称
            if (settings.TryGetValue(AppConstants.PolicyEnvKey, out envValue))
            {
                Dictionary<string, object> existing = envValue as Dictionary<string, object>;
                if (existing != null)
                {
                    return existing;
                }
            }
            if (!createIfMissing)
            {
                return null;
            }
            Dictionary<string, object> created = new Dictionary<string, object>();
            settings[AppConstants.PolicyEnvKey] = created;
            return created;
        }

        /// <summary>
        /// 判断设置中的 HTTPS_PROXY 是否指向本地代理
        /// </summary>
        public static bool PointsToLocalProxy(Dictionary<string, object> settings, int port)
        {
            Dictionary<string, object> env = GetEnv(settings, false);
            if (env == null)
            {
                return false;
            }
            // HTTPS 代理
            return IsLocalProxyUrl(FindValueIgnoreCase(env, AppConstants.EnvHttpsProxy), port);
        }

        /// <summary>
        /// 在设置的 env 中写入指向本地代理的三个变量（先移除大小写不同的同名变量，再统一写入大写形式）
        /// </summary>
        public static void ApplyLocalProxy(Dictionary<string, object> settings, int port, string noProxy)
        {
            Dictionary<string, object> env = GetEnv(settings, true);
            RemoveKeysIgnoreCase(env, ProxyEnvNames);
            string proxyUrl = BuildProxyUrl(port);
            // 写入 HTTPS 代理
            env[AppConstants.EnvHttpsProxy] = proxyUrl;
            // 写入 HTTP 代理
            env[AppConstants.EnvHttpProxy] = proxyUrl;
            // 写入不走代理的地址
            env[AppConstants.EnvNoProxy] = noProxy;
        }

        /// <summary>
        /// 不区分大小写地查找值；没有时返回空
        /// </summary>
        public static object FindValueIgnoreCase(Dictionary<string, object> dictionary, string name)
        {
            if (dictionary == null)
            {
                return null;
            }
            foreach (KeyValuePair<string, object> pair in dictionary)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }
            return null;
        }

        /// <summary>
        /// 不区分大小写地删除若干键
        /// </summary>
        public static void RemoveKeysIgnoreCase(Dictionary<string, object> dictionary, params string[] names)
        {
            if (dictionary == null)
            {
                return;
            }
            List<string> toRemove = new List<string>();
            foreach (string key in dictionary.Keys)
            {
                foreach (string name in names)
                {
                    if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    {
                        toRemove.Add(key);
                    }
                }
            }
            foreach (string key in toRemove)
            {
                dictionary.Remove(key);
            }
        }
    }
}
