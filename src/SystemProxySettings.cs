using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ClaudePacProxy
{
    /// <summary>
    /// 读写 Windows 代理设置（与“设置”页面使用同一套 WinINET 接口，修改后立即通知系统生效）
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public static class SystemProxySettings
    {
        /// <summary>
        /// 读取当前的 Windows 代理设置
        /// </summary>
        public static SystemProxyConfig Read()
        {
            SystemProxyConfig config;
            // 优先使用与设置界面一致的标志位，失败时退回旧接口
            if (TryRead(NativeMethods.INTERNET_PER_CONN_FLAGS_UI, out config))
            {
                return config;
            }
            if (TryRead(NativeMethods.INTERNET_PER_CONN_FLAGS, out config))
            {
                return config;
            }
            throw new Win32Exception(Marshal.GetLastWin32Error(), "读取 Windows 代理设置失败");
        }

        /// <summary>
        /// 打开或关闭“使用设置脚本”；打开时若 Windows 中没有脚本地址，则使用传入的备用地址
        /// </summary>
        public static void SetUseScript(bool enabled, string fallbackPacUrl)
        {
            SystemProxyConfig current = Read();
            string url = current.ScriptUrl;
            if (enabled && string.IsNullOrWhiteSpace(url))
            {
                url = fallbackPacUrl;
            }
            if (enabled && string.IsNullOrWhiteSpace(url))
            {
                // 没有地址时打开“使用设置脚本”没有意义，调用方应先让用户填写地址
                throw new InvalidOperationException("还没有脚本地址，请先在“编辑脚本地址”中填写");
            }
            Apply(BuildFlags(current.UseManualProxy, enabled, current.AutoDetect), url);
        }

        /// <summary>
        /// 写入脚本地址并打开“使用设置脚本”（一次写入，只通知一次）
        /// </summary>
        public static void EnableScriptWithUrl(string url)
        {
            SystemProxyConfig current = Read();
            Apply(BuildFlags(current.UseManualProxy, true, current.AutoDetect), url);
        }

        /// <summary>
        /// 打开或关闭“自动检测设置”
        /// </summary>
        public static void SetAutoDetect(bool enabled)
        {
            SystemProxyConfig current = Read();
            Apply(BuildFlags(current.UseManualProxy, current.UseScript, enabled), current.ScriptUrl);
        }

        /// <summary>
        /// 修改脚本地址（不改变“使用设置脚本”的开关状态）
        /// </summary>
        public static void SetScriptUrl(string url)
        {
            SystemProxyConfig current = Read();
            Apply(BuildFlags(current.UseManualProxy, current.UseScript, current.AutoDetect), url);
        }

        /// <summary>
        /// 组合连接类型标志位
        /// </summary>
        private static int BuildFlags(bool manualProxy, bool useScript, bool autoDetect)
        {
            // Windows 的标志位中始终带有“直连”
            int flags = NativeMethods.PROXY_TYPE_DIRECT;
            if (manualProxy)
            {
                // 使用手动代理服务器
                flags |= NativeMethods.PROXY_TYPE_PROXY;
            }
            if (useScript)
            {
                // 使用设置脚本
                flags |= NativeMethods.PROXY_TYPE_AUTO_PROXY_URL;
            }
            if (autoDetect)
            {
                // 自动检测设置
                flags |= NativeMethods.PROXY_TYPE_AUTO_DETECT;
            }
            return flags;
        }

        /// <summary>
        /// 写入标志位和脚本地址，并通知系统设置已变更
        /// </summary>
        private static void Apply(int flags, string scriptUrl)
        {
            // 优先写与设置界面一致的标志位，失败时退回旧接口
            if (!TryWrite(NativeMethods.INTERNET_PER_CONN_FLAGS_UI, flags, scriptUrl))
            {
                if (!TryWrite(NativeMethods.INTERNET_PER_CONN_FLAGS, flags, scriptUrl))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "写入 Windows 代理设置失败");
                }
            }
            // 通知系统和已打开的程序重新读取代理设置
            NativeMethods.InternetSetOptionWithoutBuffer(IntPtr.Zero, NativeMethods.INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
            NativeMethods.InternetSetOptionWithoutBuffer(IntPtr.Zero, NativeMethods.INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
            AppLogger.Info("已修改 Windows 代理设置：标志位=0x" + flags.ToString("X") + "，脚本地址=" + (scriptUrl ?? string.Empty));
        }

        /// <summary>
        /// 使用指定的标志位选项读取代理设置
        /// </summary>
        private static bool TryRead(int flagsOptionId, out SystemProxyConfig config)
        {
            config = null;
            int[] optionIds = new int[]
            {
                flagsOptionId,
                NativeMethods.INTERNET_PER_CONN_AUTOCONFIG_URL,
                NativeMethods.INTERNET_PER_CONN_PROXY_SERVER,
                NativeMethods.INTERNET_PER_CONN_PROXY_BYPASS
            };
            int optionSize = Marshal.SizeOf(typeof(InternetPerConnOption));
            IntPtr buffer = Marshal.AllocHGlobal(optionSize * optionIds.Length);
            try
            {
                for (int i = 0; i < optionIds.Length; i++)
                {
                    InternetPerConnOption option = new InternetPerConnOption();
                    option.dwOption = optionIds[i];
                    option.value = IntPtr.Zero;
                    Marshal.StructureToPtr(option, IntPtr.Add(buffer, i * optionSize), false);
                }
                InternetPerConnOptionList list = CreateList(buffer, optionIds.Length);
                int size = list.dwSize;
                // 读取局域网连接的代理选项
                if (!NativeMethods.InternetQueryOption(IntPtr.Zero, NativeMethods.INTERNET_OPTION_PER_CONNECTION_OPTION, ref list, ref size))
                {
                    return false;
                }
                InternetPerConnOption[] results = new InternetPerConnOption[optionIds.Length];
                for (int i = 0; i < optionIds.Length; i++)
                {
                    results[i] = (InternetPerConnOption)Marshal.PtrToStructure(IntPtr.Add(buffer, i * optionSize), typeof(InternetPerConnOption));
                }
                // 标志位存放在联合体的低 32 位
                int flags = (int)(results[0].value.ToInt64() & 0xFFFFFFFF);
                config = new SystemProxyConfig();
                // 使用手动代理服务器
                config.UseManualProxy = (flags & NativeMethods.PROXY_TYPE_PROXY) != 0;
                // 使用设置脚本
                config.UseScript = (flags & NativeMethods.PROXY_TYPE_AUTO_PROXY_URL) != 0;
                // 自动检测设置
                config.AutoDetect = (flags & NativeMethods.PROXY_TYPE_AUTO_DETECT) != 0;
                config.ScriptUrl = TakeString(results[1].value);
                config.ManualProxyServer = TakeString(results[2].value);
                config.ManualBypass = TakeString(results[3].value);
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// 使用指定的标志位选项写入代理设置
        /// </summary>
        private static bool TryWrite(int flagsOptionId, int flags, string scriptUrl)
        {
            int optionSize = Marshal.SizeOf(typeof(InternetPerConnOption));
            IntPtr buffer = Marshal.AllocHGlobal(optionSize * 2);
            IntPtr urlPointer = Marshal.StringToHGlobalUni(scriptUrl ?? string.Empty);
            try
            {
                InternetPerConnOption flagsOption = new InternetPerConnOption();
                flagsOption.dwOption = flagsOptionId;
                flagsOption.value = new IntPtr(flags);
                Marshal.StructureToPtr(flagsOption, buffer, false);

                InternetPerConnOption urlOption = new InternetPerConnOption();
                // PAC 脚本地址选项
                urlOption.dwOption = NativeMethods.INTERNET_PER_CONN_AUTOCONFIG_URL;
                urlOption.value = urlPointer;
                Marshal.StructureToPtr(urlOption, IntPtr.Add(buffer, optionSize), false);

                InternetPerConnOptionList list = CreateList(buffer, 2);
                // 写入局域网连接的代理选项
                return NativeMethods.InternetSetOption(IntPtr.Zero, NativeMethods.INTERNET_OPTION_PER_CONNECTION_OPTION, ref list, list.dwSize);
            }
            finally
            {
                Marshal.FreeHGlobal(urlPointer);
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// 创建指向局域网设置的选项列表
        /// </summary>
        private static InternetPerConnOptionList CreateList(IntPtr options, int count)
        {
            InternetPerConnOptionList list = new InternetPerConnOptionList();
            list.dwSize = Marshal.SizeOf(typeof(InternetPerConnOptionList));
            // 空指针表示局域网（默认连接）设置
            list.pszConnection = IntPtr.Zero;
            list.dwOptionCount = count;
            list.dwOptionError = 0;
            list.pOptions = options;
            return list;
        }

        /// <summary>
        /// 读取系统返回的字符串并释放其内存
        /// </summary>
        private static string TakeString(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
            {
                return null;
            }
            string value = Marshal.PtrToStringUni(pointer);
            NativeMethods.GlobalFree(pointer);
            return value;
        }
    }
}
