using System;
using System.Collections.Generic;
#if NET
using System.Text.Encodings.Web;
using System.Text.Json;
#else
using System.Web.Script.Serialization;
#endif

namespace ClaudePacProxy
{
    /// <summary>
    /// JSON 读写的统一入口：Windows 版（.NET Framework）使用 JavaScriptSerializer，
    /// 跨平台版（.NET 10）使用 System.Text.Json。两者对外行为一致：
    /// 通用解析时对象为 Dictionary&lt;string, object&gt;、数组为 object[]、数字为 int/long/decimal。
    /// 本文件需要保持 C# 5 语法（Windows 版用系统自带的 csc 编译），新语法只能写在 #if NET 分支里。
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/12/02
    /// </remarks>
    public static class JsonCodec
    {
#if NET
        /// <summary>
        /// 序列化选项：中文与 &amp; &lt; &gt; 等字符原样输出，读取时属性名不区分大小写
        /// </summary>
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true
        };
#endif

        /// <summary>
        /// 解析为通用对象树；内容不是合法 JSON 时抛出异常
        /// </summary>
        public static object DeserializeObject(string json)
        {
#if NET
            using (JsonDocument document = JsonDocument.Parse(json))
            {
                return ToPlainObject(document.RootElement);
            }
#else
            return new JavaScriptSerializer().DeserializeObject(json);
#endif
        }

        /// <summary>
        /// 解析为指定类型
        /// </summary>
        public static T Deserialize<T>(string json)
        {
#if NET
            return JsonSerializer.Deserialize<T>(json, Options);
#else
            return new JavaScriptSerializer().Deserialize<T>(json);
#endif
        }

        /// <summary>
        /// 序列化为紧凑 JSON（字典、数组、普通对象均可）
        /// </summary>
        public static string Serialize(object value)
        {
#if NET
            return JsonSerializer.Serialize(value, value == null ? typeof(object) : value.GetType(), Options);
#else
            return new JavaScriptSerializer().Serialize(value);
#endif
        }

#if NET
        /// <summary>
        /// 把 JsonElement 转成与 JavaScriptSerializer 一致的通用对象
        /// </summary>
        private static object ToPlainObject(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> map = new Dictionary<string, object>();
                    foreach (JsonProperty property in element.EnumerateObject())
                    {
                        map[property.Name] = ToPlainObject(property.Value);
                    }
                    return map;
                case JsonValueKind.Array:
                    List<object> items = new List<object>();
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        items.Add(ToPlainObject(item));
                    }
                    return items.ToArray();
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.Number:
                    // 整数优先用 int，再用 long；带小数时用 decimal，保留原有的小数位数
                    if (element.TryGetInt32(out int intValue))
                    {
                        return intValue;
                    }
                    if (element.TryGetInt64(out long longValue))
                    {
                        return longValue;
                    }
                    return element.GetDecimal();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
#endif
    }
}
