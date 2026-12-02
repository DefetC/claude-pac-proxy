# Claude PAC 代理（claude-pac-proxy）

让 Windows 上的 Claude 桌面应用（Code 标签页）和 Claude Code CLI **按 PAC 规则逐个请求分流**的托盘小工具。

> 本项目与 Anthropic 无关，不是官方工具。它只修改当前用户的注册表策略和 Claude Code 用户设置，随时可以一键恢复。

## 下载

到 [Releases 页面](https://github.com/DefetC/claude-pac-proxy/releases/latest) 下载最新版本：

| 文件 | 说明 |
|---|---|
| `ClaudePacProxy-vX.Y.Z-win-x64.zip` | **推荐**：程序 + `恢复默认.cmd` + README + LICENSE，解压即用 |
| `ClaudePacProxy.exe` | 只有程序本身，下载后直接双击运行 |
| `SHA256SUMS.txt` | 上面两个文件的 SHA-256 校验值 |

运行环境：Windows 10 / 11（自带 .NET Framework 4.8），64 位，普通用户权限即可，无需安装。exe 没有代码签名，第一次运行时 Windows SmartScreen 可能提示“已保护你的电脑”，点「更多信息 → 仍要运行」即可；也可以按下文自行编译。

## 解决什么问题

公司或学校网络常用 PAC（代理自动配置脚本）按域名分流：AI 网站走一个代理，海外网站走另一个代理，内网直连。浏览器会对每个请求执行 PAC，但 Claude 桌面应用的 Code 会话不会：

1. 每次启动 Code 会话时，桌面应用**只用 `api.anthropic.com` 问一次 PAC**；
2. 把得到的代理作为**整个会话的统一代理**写入 `HTTPS_PROXY` / `HTTP_PROXY`，`NO_PROXY` 写死为本机地址；
3. 会话里的所有程序（远程 MCP、`uvx`、`npx`、git、curl……）都继承这个代理。

结果是 PAC 的分流规则被压成了“所有请求都走 AI 代理”。AI 代理通常只放行 AI 网站，于是内网 MCP、pypi、npm 等全部连不上。会话里的程序都没有 PAC 引擎，只认一个固定的代理地址，所以靠修改配置无法解决。

本工具在本机运行一个小型 HTTP 代理（默认 `127.0.0.1:18080`），作为 Claude 唯一的代理地址，**替 Claude 对每个请求执行 PAC**，再按结果直连或转发给对应的上游代理，效果等同于浏览器。

```
Claude 会话（HTTPS_PROXY=http://127.0.0.1:18080）
   │
   └─ 本工具（127.0.0.1:18080）── 对每个请求执行 PAC（Windows 自带的 WinHTTP）
          ├─ api.anthropic.com → PROXY ai-proxy.example.com:80
          ├─ github.com        → PROXY overseas-proxy.example.com:8080
          └─ pypi.org、内网    → DIRECT
```

## 功能

- **逐请求执行 PAC**：交给 Windows 自带的 WinHTTP 执行，判断逻辑与系统一致，不自己解析 PAC；支持 HTTPS 隧道（CONNECT）和普通 HTTP；上游代理失败时依次尝试下一个，失败的代理冷却 60 秒。
- **三种接管方式，可同时开启**（见下文）：Claude Code 托管策略、桌面版代理策略、CLI 用户设置。
- **PAC 来源可切换**：
  - **固定脚本地址**（默认）：Claude 始终使用你填写的 PAC，不受 Windows「使用设置脚本」开关影响；
  - **跟随 Windows 代理设置**：与浏览器一致，判定顺序为自动检测（WPAD）→ 设置脚本 → 手动代理 → 直连。
- **PAC 本地缓存**（默认开启）：PAC 地址下载不到时，改用上一次成功下载的副本，在线地址恢复后自动改回。
- **PAC 走不通时阻止连接**（默认开启）：PAC 拿不到、没有设置，或 PAC 给出的代理全部连不上时，直接返回 `503`，不会悄悄改为直连；用系统通知提醒，并控制频率（首次立即提醒，之后至少间隔 10 分钟）。
- **托盘菜单直接切换 Windows 代理设置**：「使用设置脚本」「自动检测设置」、编辑脚本地址（Claude 和 Windows 的地址可分别保存），以及「启动时自动打开使用设置脚本」，应对开机时被其他软件清除系统代理的情况。
- **安全退出**：退出、注销（未开启开机自启时）、程序崩溃或端口被占用时，自动撤销接管，避免 Claude 指向一个没有程序监听的端口。
- **零依赖**：C#，.NET Framework 4.8（Windows 10/11 自带），编译产物约 120 KB，普通用户权限运行。

## 三种接管方式

| 菜单项 | 写入位置 | 接管范围 | 生效时机 | 默认 |
|---|---|---|---|---|
| 接管 Claude Code（托管策略） | `HKCU\SOFTWARE\Policies\ClaudeCode` 的 `Settings`（JSON）中 `env` 的 `HTTPS_PROXY` / `HTTP_PROXY` / `NO_PROXY` | 桌面版 Code 会话、独立 CLI、IDE 插件 | 新开的 CLI 立即生效；桌面版需重启 | 开 |
| 接管 Claude 桌面版全部流量（桌面版代理策略） | `HKCU\SOFTWARE\Policies\Claude` 的 `egressProxyUrl` | 桌面版自身流量（聊天页、Cowork）及其运行的会话，不含独立 CLI | 桌面版只在启动时读取，需重启 | 关 |
| 接管 Claude Code CLI（用户设置） | `%USERPROFILE%\.claude\settings.json`（或 `CLAUDE_CONFIG_DIR` 下）中 `env` 的三个变量 | 独立 CLI、IDE 插件 | 新开的 CLI 立即生效 | 关 |

- 托管策略优先级最高（托管策略 > 命令行参数 > 项目设置 > 用户设置），其他工具改动 `settings.json` 也盖不过它。
- 桌面版启动会话时如果已经设置了代理变量，会话会忽略 `settings.json` 中的同名变量，所以「用户设置」一般只影响 CLI。
- 「桌面版代理策略」让桌面版的全部流量都经过本工具：本工具没有运行时，桌面版会连不上。`HKLM\SOFTWARE\Policies\Claude` 下存在机器级策略时，桌面版会忽略 HKCU 下的策略。
- 每种方式第一次写入前都会备份原值，关闭时按备份恢复；`settings.json` 如果在接管期间被其他工具改过，只还原三个代理变量，保留别人的修改。
- 发现接管值被其他程序改掉时，只记录日志并提醒，不会自动写回；在菜单中点一下该项即可重新写入。

## 编译

不需要安装任何 SDK：

```powershell
.\build.cmd
```

使用 Windows 自带的 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，产物为 `bin\ClaudePacProxy.exe`。程序运行中时 exe 被占用，需要先在托盘菜单中退出再编译。

## 使用

1. 双击 `ClaudePacProxy.exe`（下载的 zip 包和自行编译的产物都在 `bin\` 下），任务栏右下角出现带字母 **P** 的圆形图标，左键或右键单击打开菜单。
2. 「Claude 的 PAC 规则 → 编辑脚本地址…」，填写你的 PAC 地址（例如 `http://pac.example.com/proxy.pac`），可以点「测试」检查能否下载。
3. 勾选「接管 Claude Code（托管策略）」，按提示重启 Claude 桌面版。
4. 需要时勾选「开机自启」。

托盘图标颜色：绿色为正常接管；黄色为最近 1 分钟 PAC 不可用或上游连接失败；红色为本地代理未运行，或最近 1 分钟有连接被阻止；灰色为未接管。

### 菜单

```
状态：已接管（托管策略） · 端口 18080 · 连接 123（失败 0，阻止 0）
Claude：固定脚本地址 · 本地缓存 开 · 走不通时阻止
Windows：设置脚本 开 · 自动检测 关
───────────────
✔ 接管 Claude Code（托管策略：桌面版 Code 会话 + CLI）
  接管 Claude 桌面版全部流量（桌面版代理策略）
  接管 Claude Code CLI（写入用户设置 settings.json）
───────────────
Claude 的 PAC 规则 ▸   固定脚本地址 / 跟随 Windows 代理设置、编辑脚本地址、
                        本地缓存开关、PAC 走不通时阻止连接
Windows 代理设置 ▸     使用设置脚本、自动检测设置、编辑脚本地址、
                        启动时自动打开“使用设置脚本”、打开 Windows 代理设置页
───────────────
启动 Claude / 重启 Claude
───────────────
打开日志 / 打开配置文件 / 开机自启 / 退出
```

### 什么时候需要重启 Claude

| 操作 | 是否需要重启 |
|---|---|
| 切换 PAC 来源、修改脚本地址、开关本地缓存或「阻止连接」 | 不需要，立即生效 |
| 开关托管策略 | 桌面版需要重启；新开的 CLI 立即生效 |
| 开关桌面版代理策略 | 桌面版需要重启 |
| 开关 CLI 用户设置 | 不需要重启桌面版；新开的 CLI 立即生效 |

## 配置与数据文件

数据目录为 `%USERPROFILE%\.claude-pac-proxy\`：

| 文件 | 说明 |
|---|---|
| `config.json` | 配置文件（菜单「打开配置文件」），修改后需重启本工具 |
| `logs\proxy-yyyyMMdd.log` | 日志，每个连接一行，保留 7 天 |
| `pac-cache\*.pac` | PAC 本地缓存，可随时删除 |
| `claude-policy-backup.json`、`desktop-egress-backup.json`、`cli-settings-backup.json` | 三种接管方式的原值备份（接管期间存在） |

`config.json` 主要字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `ListenPort` | `18080` | 本地代理端口 |
| `NoProxy` | `localhost,127.0.0.1,::1,.local` | 接管时写入的 `NO_PROXY`，这些地址不经过本工具（可加上内网域名，例如 `.corp.example.com`） |
| `PacSource` | `Fixed` | PAC 来源：`Fixed` 固定脚本地址，`Windows` 跟随 Windows |
| `ClaudePacUrl` | `null` | Claude 使用的固定脚本地址 |
| `PacCacheEnabled` | `true` | 是否启用 PAC 本地缓存 |
| `BlockWhenPacFails` | `true` | PAC 走不通时是否阻止连接（不直连） |
| `FallbackDirect` | `true` | 仅在关闭「阻止连接」时起作用：PAC 给出的代理全部连不上时是否兜底直连 |
| `TakeoverEnabled` / `DesktopEgressEnabled` / `CliSettingsEnabled` | `false` | 三种接管方式是否开启（由菜单维护） |
| `AutoEnableScriptOnStartup` | `false` | 启动时是否自动打开 Windows 的「使用设置脚本」 |

## 恢复默认与卸载

- 在菜单中取消勾选某种接管方式：恢复为接管前的原值。
- 菜单「退出」：撤销所有接管，但记住选择，下次启动时自动恢复。
- 双击 `恢复默认.cmd`（只下载了 exe 时，运行 `ClaudePacProxy.exe --restore`，效果相同）：结束本工具，清除三种接管方式写入的内容及备份，并关闭配置中的接管。Windows 代理设置不做改动。

卸载：先运行 `恢复默认.cmd`，再关闭「开机自启」，最后删除程序目录和 `%USERPROFILE%\.claude-pac-proxy`。

## 已知限制

- 仅支持 Windows。
- 不支持 SOCKS 上游代理（WinHTTP 本身也不支持），PAC 中的 SOCKS 条目会被跳过；不处理需要用户名密码的上游代理认证。
- 普通 HTTP 请求每个连接只转发一个请求（统一改为 `Connection: close`）；HTTPS 隧道不受影响。
- 「自动检测设置」（WPAD）在公司网络之外可能会超时，本工具在后台检测并缓存结果，不会阻塞请求。
- exe 未做代码签名，可能被 SmartScreen 提示。
- 本工具依赖 Claude 桌面应用与 Claude Code 当前读取托管策略、`egressProxyUrl`、用户设置的方式（2026 年 12 月在 Claude 桌面版 6.28899、Claude Code 2.1.3xx 上验证），后续版本如有变化可能需要调整。

## 许可证

[MIT](LICENSE)
