# Claude PAC 代理（claude-pac-proxy）

让 Claude 桌面应用（Code 标签页）和 Claude Code CLI **按 PAC 规则逐个请求分流**的小工具，支持 Windows 与 macOS：

- **Windows 版**：托盘程序，功能最完整。
- **macOS 版**：命令行 + 后台服务（终端里的交互菜单，暂无图形界面），覆盖最常用的“Claude 单独指定 PAC，PAC 走不通时阻止”。

> 本项目与 Anthropic 无关，不是官方工具。它只修改 Claude Code 的托管设置、Claude 桌面版的代理策略或 Claude Code 用户设置，随时可以一键恢复。

## 下载

到 [Releases 页面](https://github.com/DefetC/claude-pac-proxy/releases/latest) 下载最新版本：

| 文件 | 说明 |
|---|---|
| `ClaudePacProxy-vX.Y.Z-win-x64.zip` | Windows **推荐**：程序 + `恢复默认.cmd` + README + LICENSE，解压即用 |
| `ClaudePacProxy.exe` | Windows：只有程序本身，下载后直接双击运行 |
| `claude-pac-proxy-macos-arm64.tar.gz` | macOS（Apple 芯片：M1 及以后） |
| `claude-pac-proxy-macos-x64.tar.gz` | macOS（Intel 芯片） |
| `SHA256SUMS.txt`、`SHA256SUMS-macos.txt` | SHA-256 校验值 |

- Windows：Windows 10 / 11（自带 .NET Framework 4.8），64 位，普通用户权限即可，无需安装。exe 没有代码签名，第一次运行时 SmartScreen 可能提示“已保护你的电脑”，点「更多信息 → 仍要运行」即可。
- macOS：自带运行时的单个可执行文件，无需安装 .NET；只做了临时签名（ad-hoc），没有经过 Apple 公证，安装方法见 [macOS 版](#macos-版)。

## 解决什么问题

公司或学校网络常用 PAC（代理自动配置脚本）按域名分流：AI 网站走一个代理，海外网站走另一个代理，内网直连。浏览器会对每个请求执行 PAC，但 Claude 桌面应用的 Code 会话不会：

1. 每次启动 Code 会话时，桌面应用**只用 `api.anthropic.com` 问一次 PAC**；
2. 把得到的代理作为**整个会话的统一代理**写入 `HTTPS_PROXY` / `HTTP_PROXY`，`NO_PROXY` 写死为本机地址；
3. 会话里的所有程序（远程 MCP、`uvx`、`npx`、git、curl……）都继承这个代理。

结果是 PAC 的分流规则被压成了“所有请求都走 AI 代理”。AI 代理通常只放行 AI 网站，于是内网 MCP、pypi、npm 等全部连不上。会话里的程序都没有 PAC 引擎，只认一个固定的代理地址，所以靠修改配置无法解决。

本工具在本机运行一个小型 HTTP 代理（默认 `127.0.0.1:18080`），作为 Claude 唯一的代理地址，**替 Claude 对每个请求执行 PAC**，再按结果直连或转发给对应的上游代理，效果等同于浏览器。PAC 交给系统自带的引擎执行（Windows 用 WinHTTP，macOS 用 CFNetwork），判断逻辑与系统一致，不自己解析 PAC；只在脚本末尾追加一小段包装代码，让系统引擎也认得 `SOCKS5`、`SOCKS4` 写法（见“已知限制”）。

```
Claude 会话（HTTPS_PROXY=http://127.0.0.1:18080）
   │
   └─ 本工具（127.0.0.1:18080）── 对每个请求执行 PAC
          ├─ api.anthropic.com → PROXY ai-proxy.example.com:80
          ├─ github.com        → PROXY overseas-proxy.example.com:8080
          └─ pypi.org、内网    → DIRECT
```

## 两个版本的功能对比

| 功能 | Windows 版 | macOS 版 |
|---|---|---|
| 界面 | 托盘菜单 | 终端菜单 + 子命令（暂无菜单栏图标） |
| 固定使用指定的 PAC 地址（不受系统代理开关影响） | ✔ | ✔ |
| 跟随系统代理设置 | ✔ | 暂不支持 |
| PAC 本地缓存（PAC 地址下载不到时用上一份） | ✔ | ✔ |
| PAC 走不通时阻断连接、不直连，并弹出提醒 | ✔ | ✔ |
| 上游代理：HTTP 代理（PAC 中的 `PROXY`） | ✔ | ✔ |
| 上游代理：SOCKS 代理（按 SOCKS5 连接，不带认证；PAC 中 `SOCKS`、`SOCKS4`、`SOCKS5` 写法都可以） | ✔ | ✔ |
| **接管 Claude Code**（托管策略）<br>生效范围：桌面版的 Code 会话 + CLI + IDE 插件，**推荐** | ✔ | ✔（开关时需要输入一次管理员密码） |
| **接管 Claude 桌面版全部流量**（桌面版代理策略）<br>生效范围：桌面版的聊天页、Cowork、Code 会话，不含 CLI | ✔ | 暂不支持 |
| **只接管 CLI**（写入用户设置 `settings.json`）<br>生效范围：CLI + IDE 插件，不含桌面版 | ✔ | ✔ |
| 开机自启 | ✔ | ✔（意外退出会自动重启） |
| 在菜单里开关系统代理（使用设置脚本、自动检测） | ✔ | 不涉及 |
| 执行 PAC 的引擎 | 系统自带的 WinHTTP | 系统自带的 CFNetwork |

三种接管方式可以同时开启，一般只开「接管 Claude Code」就够了。各方式写入的位置和注意事项，见下面 Windows 版、macOS 版的说明。

共同的功能：

- **逐请求执行 PAC**：支持 HTTPS 隧道（CONNECT）和普通 HTTP；上游可以是 HTTP 代理或 SOCKS5 代理（目标域名交给代理解析）；上游代理失败时依次尝试下一个，失败的代理冷却 60 秒。
- **PAC 本地缓存**（默认开启）：PAC 地址下载不到时，改用上一次成功下载的副本，在线地址恢复后自动改回。
- **PAC 走不通时阻止连接**（默认开启）：PAC 拿不到、没有设置、没有给出本工具能用的路线（例如只写了不支持的代理类型），或 PAC 给出的代理全部连不上时，直接返回 `503`，不会悄悄改为直连；用系统通知提醒，并控制频率（首次立即提醒，之后至少间隔 10 分钟）。PAC 明确判定为 `DIRECT` 的地址照常直连；PAC 在候选里写了 `DIRECT`（例如 `PROXY a:8080; DIRECT`）时，前面的代理都连不上会按 PAC 的意思改为直连。
- **接管前备份、关闭时按原样恢复**；发现接管值被其他程序改掉时，只记录日志并提醒，不会自动写回。

---

## Windows 版

### 三种接管方式

| 菜单项 | 写入位置 | 接管范围 | 生效时机 | 默认 |
|---|---|---|---|---|
| 接管 Claude Code（托管策略） | `HKCU\SOFTWARE\Policies\ClaudeCode` 的 `Settings`（JSON）中 `env` 的 `HTTPS_PROXY` / `HTTP_PROXY` / `NO_PROXY` | 桌面版 Code 会话、独立 CLI、IDE 插件 | 新开的 CLI 立即生效；桌面版需重启 | 开 |
| 接管 Claude 桌面版全部流量（桌面版代理策略） | `HKCU\SOFTWARE\Policies\Claude` 的 `egressProxyUrl` | 桌面版自身流量（聊天页、Cowork）及其运行的会话，不含独立 CLI | 桌面版只在启动时读取，需重启 | 关 |
| 接管 Claude Code CLI（用户设置） | `%USERPROFILE%\.claude\settings.json`（或 `CLAUDE_CONFIG_DIR` 下）中 `env` 的三个变量 | 独立 CLI、IDE 插件 | 新开的 CLI 立即生效 | 关 |

- 托管策略优先级最高（托管策略 > 命令行参数 > 项目设置 > 用户设置），其他工具改动 `settings.json` 也盖不过它。
- 桌面版启动会话时如果已经设置了代理变量，会话会忽略 `settings.json` 中的同名变量，所以「用户设置」一般只影响 CLI。
- 「桌面版代理策略」让桌面版的全部流量都经过本工具：本工具没有运行时，桌面版会连不上。`HKLM\SOFTWARE\Policies\Claude` 下存在机器级策略时，桌面版会忽略 HKCU 下的策略。
- `settings.json` 如果在接管期间被其他工具改过，关闭时只还原三个代理变量，保留别人的修改。

### 使用

1. 双击 `ClaudePacProxy.exe`（下载的 zip 包和自行编译的产物都在 `bin\` 下），任务栏右下角出现带字母 **P** 的圆形图标，左键或右键单击打开菜单。
2. 「Claude 的 PAC 规则 → 编辑脚本地址…」，填写你的 PAC 地址（例如 `http://pac.example.com/proxy.pac`），可以点「测试」检查能否下载。
3. 勾选「接管 Claude Code（托管策略）」，按提示重启 Claude 桌面版。
4. 需要时勾选「开机自启」。

托盘图标颜色：绿色为正常接管；黄色为最近 1 分钟 PAC 不可用或上游连接失败；红色为本地代理未运行，或最近 1 分钟有连接被阻止；灰色为未接管。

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

| 操作 | 是否需要重启 Claude |
|---|---|
| 切换 PAC 来源、修改脚本地址、开关本地缓存或「阻止连接」 | 不需要，立即生效 |
| 开关托管策略 | 桌面版需要重启；新开的 CLI 立即生效 |
| 开关桌面版代理策略 | 桌面版需要重启 |
| 开关 CLI 用户设置 | 不需要重启桌面版；新开的 CLI 立即生效 |

### 编译

不需要安装任何 SDK：

```powershell
.\build.cmd
```

使用 Windows 自带的 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，产物为 `bin\ClaudePacProxy.exe`。程序运行中时 exe 被占用，需要先在托盘菜单中退出再编译。

### 恢复默认与卸载

- 在菜单中取消勾选某种接管方式：恢复为接管前的原值。
- 菜单「退出」：撤销所有接管，但记住选择，下次启动时自动恢复。
- 双击 `恢复默认.cmd`（只下载了 exe 时，运行 `ClaudePacProxy.exe --restore`，效果相同）：结束本工具，清除三种接管方式写入的内容及备份，并关闭配置中的接管。Windows 代理设置不做改动。

卸载：先运行 `恢复默认.cmd`，再关闭「开机自启」，最后删除程序目录和 `%USERPROFILE%\.claude-pac-proxy`。

---

## macOS 版

### 安装

用 `curl` 下载不会带上“来自互联网”的隔离标记，可以直接运行（Intel 芯片把 `arm64` 换成 `x64`）：

```bash
curl -L https://github.com/DefetC/claude-pac-proxy/releases/latest/download/claude-pac-proxy-macos-arm64.tar.gz | tar xz
./claude-pac-proxy-macos-arm64/claude-pac-proxy install    # 安装到 ~/.local/bin/claude-pac-proxy
```

用浏览器下载时，第一次运行前先去掉隔离标记，否则系统会提示“无法验证开发者”：

```bash
xattr -d com.apple.quarantine claude-pac-proxy-macos-arm64/claude-pac-proxy
```

`install` 会提示是否需要把 `~/.local/bin` 加进 `PATH`。

### 使用

直接运行 `claude-pac-proxy` 打开交互菜单，结构与 Windows 版的托盘菜单对应：

```
Claude PAC 代理 1.1.0（macOS）
状态：后台服务运行中（进程 4321，已运行 2 小时）· 端口 18080 · 连接 123（失败 0）
Claude：固定脚本地址 · 本地缓存 开 · 走不通时阻止
地址：http://pac.example.com/proxy.pac（缓存保存于 2026-12-02 10:00）
接管：托管策略 已生效 · CLI 设置 未开启
开机自启：开
────────────────────────────────────────────
  1. [✔] 接管 Claude Code（托管策略：桌面版 Code 会话 + CLI，需要管理员密码）
  2. [ ] 接管 Claude Code CLI（写入用户设置 settings.json）

  3.     编辑脚本地址…
  4.     测试脚本地址
  5. [✔] 脚本地址下载不到时使用本地缓存
  6. [✔] PAC 走不通时阻止连接（不直连）

  7.     停止后台服务
  8.     重启后台服务
  9. [✔] 开机自启（登录后自动启动后台服务）

 10.     重启 Claude 桌面版
 11.     查看最近日志
 12.     打开配置文件
 13.     恢复默认（撤销接管并删除后台服务）
  0. 退出菜单（后台服务继续运行）
```

也可以直接用子命令（`claude-pac-proxy help` 查看全部）：

```bash
claude-pac-proxy pac set http://pac.example.com/proxy.pac   # 设置脚本地址（先测试能否下载）
claude-pac-proxy autostart on                               # 登录后自动启动后台服务
claude-pac-proxy start                                      # 启动后台服务
claude-pac-proxy takeover policy on                         # 接管桌面版 Code 会话 + CLI（需要管理员密码）
claude-pac-proxy restart-claude                             # 重启 Claude 桌面版，使托管策略生效
claude-pac-proxy status                                     # 查看状态
claude-pac-proxy resolve https://api.anthropic.com/         # 看某个网址按当前规则走哪条路线
claude-pac-proxy logs -f                                    # 持续查看日志
```

### 两种接管方式

| 方式 | 写入位置 | 接管范围 | 说明 |
|---|---|---|---|
| `takeover policy`（托管策略） | `/Library/Application Support/ClaudeCode/managed-settings.json` 中 `env` 的三个变量 | 桌面版 Code 会话、独立 CLI、IDE 插件 | 优先级最高；目录属于系统，开关时会通过 `sudo` 询问登录密码；桌面版需重启才生效。原文件（例如公司 IT 下发的配置）会先备份到同目录的 `.claude-pac-proxy-backup.json`，关闭时按原样恢复 |
| `takeover cli`（CLI 用户设置） | `~/.claude/settings.json`（或 `CLAUDE_CONFIG_DIR` 下）中 `env` 的三个变量 | 独立 CLI、IDE 插件 | 不需要管理员密码；规则与 Windows 版相同 |

- 设备上有 MDM 下发的 Claude Code 托管配置描述文件时，它的优先级更高，`managed-settings.json` 不生效。
- 后台服务停止时会撤销「CLI 用户设置」；托管策略需要管理员权限，保持不变，**后台服务停止期间 Claude 的请求会连不上**（等同阻止）。需要时运行 `claude-pac-proxy takeover policy off` 撤销。开启开机自启后，后台服务由 launchd 管理，意外退出会自动重启。

### 后台服务

- 由 launchd 管理：`~/Library/LaunchAgents/io.github.defetc.claude-pac-proxy.plist`，运行 `claude-pac-proxy run`。launchd 启动的进程不继承终端里的代理变量。
- 修改配置（地址、缓存、阻止开关）后，后台服务在 2 秒内自动生效；改端口需要 `restart`。
- 状态写在数据目录的 `status.json`，命令行读取它显示运行状态。

### 卸载

```bash
claude-pac-proxy restore --yes      # 撤销两种接管（托管策略需要管理员密码），停止并删除后台服务
rm ~/.local/bin/claude-pac-proxy
rm -rf ~/.claude-pac-proxy
```

---

## 配置与数据文件

数据目录为用户目录下的 `.claude-pac-proxy`（Windows：`%USERPROFILE%\.claude-pac-proxy\`，macOS：`~/.claude-pac-proxy/`），可用环境变量 `CLAUDE_PAC_PROXY_DATA_DIR` 改到别处（测试或多实例时）：

| 文件 | 说明 |
|---|---|
| `config.json` | 配置文件 |
| `logs/proxy-yyyyMMdd.log` | 日志，每个连接一行，保留 7 天 |
| `pac-cache/*.pac` | PAC 本地缓存，可随时删除 |
| `claude-policy-backup.json`、`desktop-egress-backup.json`、`cli-settings-backup.json` | 接管前的原值备份（接管期间存在；macOS 的托管策略备份在托管设置同目录） |
| `status.json` | 仅 macOS：后台服务状态 |

`config.json` 主要字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `ListenPort` | `18080` | 本地代理端口 |
| `NoProxy` | `localhost,127.0.0.1,::1,.local` | 接管时写入的 `NO_PROXY`，这些地址不经过本工具（可加上内网域名，例如 `.corp.example.com`） |
| `PacSource` | `Fixed` | PAC 来源：`Fixed` 固定脚本地址，`Windows` 跟随 Windows（仅 Windows 版） |
| `ClaudePacUrl` | `null` | Claude 使用的固定脚本地址 |
| `PacCacheEnabled` | `true` | 是否启用 PAC 本地缓存 |
| `BlockWhenPacFails` | `true` | PAC 走不通时是否阻止连接（不直连） |
| `FallbackDirect` | `true` | 仅在关闭「阻止连接」时起作用：PAC 给出的代理全部连不上时是否兜底直连 |
| `TakeoverEnabled` / `DesktopEgressEnabled` / `CliSettingsEnabled` | `false` | 托管策略、桌面版代理策略（仅 Windows）、CLI 用户设置是否开启（由菜单或命令维护） |
| `AutoEnableScriptOnStartup` | `false` | 启动时是否自动打开 Windows 的「使用设置脚本」（仅 Windows 版） |

## 已知限制

- SOCKS 上游代理只支持“无需认证”的 SOCKS5；要求用户名密码的 SOCKS 代理、只支持 SOCKS4 的代理连不上（开启阻止时按“代理连不上”阻断）。HTTP 上游代理同样不处理用户名密码认证（`407`）。
- PAC 里的 `SOCKS5`、`SOCKS4` 写法不是正式标准：网景最初的 PAC 规范只有 `DIRECT`、`PROXY`、`SOCKS` 三个关键字，`SOCKS4`、`SOCKS5` 是浏览器（Firefox、Chrome）后来加的扩展。系统自带的引擎只认得最初那三个——Windows 的 WinHTTP（实测 Windows 11 build 26300）和 macOS 的 CFNetwork 都会悄悄丢掉 `SOCKS5`、`SOCKS4` 条目。本工具在执行前给脚本末尾追加一小段包装代码（`PacScriptWrapper`），只改返回值：把这两种写法改写成 `SOCKS`（本工具对 SOCKS 一律按 SOCKS5 连接），原脚本的判断逻辑不变；脚本定义了 `FindProxyForURLEx`（Windows 的 IPv6 扩展）时一并包装。Windows 上 WinHTTP 只能执行网址上的 PAC，所以由本工具自己下载脚本（每 10 分钟重新下载一次），包装后通过只监听本机的小服务（`127.0.0.1` 上的随机端口）交给 WinHTTP；地址里带内容版本号，内容变化时 WinHTTP 会重新读取。这依赖系统引擎继续认得 `SOCKS` 关键字，如果以后的 Windows 或 macOS 改了这一点，相关地址会按“没有可用路线”阻断，不会悄悄直连。
- PAC 返回结果里一条可用条目都没有（只有不认得的写法，或返回 `null`）时按“没有可用路线”处理；返回空字符串时 WinHTTP 视为 `DIRECT`。
- 普通 HTTP 请求每个连接只转发一个请求（统一改为 `Connection: close`）；HTTPS 隧道不受影响。
- Windows：「自动检测设置」（WPAD）在公司网络之外可能会超时，本工具在后台检测并缓存结果，不会阻塞请求。
- 程序没有正式的代码签名：Windows 可能被 SmartScreen 提示；macOS 版只有临时签名，未经 Apple 公证。
- macOS 版没有图形界面，不支持「桌面版代理策略」和「跟随系统代理设置」；暂不支持 Linux。
- 本工具依赖 Claude 桌面应用与 Claude Code 当前读取托管设置、`egressProxyUrl`、用户设置的方式（2026 年 12 月在 Claude 桌面版 6.28899、Claude Code 2.1.3xx 上验证），后续版本如有变化可能需要调整。

## 二次开发

欢迎继续完善，尤其是 macOS 版。

### 项目结构

```
src/            Windows 版（WinForms 托盘程序）+ 与平台无关的共享代码
mac/            macOS 版（.NET 10 控制台程序），通过 <Compile Include="../src/..."> 链接共享代码
  src/          macOS 专属：CFNetwork 执行 PAC、托管设置文件、launchd、通知、交互菜单
  tests/        macOS 集成测试脚本（在 GitHub Actions 的 macOS 机器上运行）
.github/workflows/macos.yml   编译（arm64 与 x64）、集成测试、打包；打 v* 标签时附加到 Release
build.cmd       Windows 版编译脚本
```

两个版本共用的代码：本地代理 `LocalProxyServer`、SOCKS5 握手 `Socks5Handshake`、PAC 包装代码 `PacScriptWrapper`、路线接口 `IRouteResolver`、阻止提醒 `BlockMonitor`、接管接口 `ITakeoverMechanism` 与 `CliSettingsTakeover`、配置 `AppConfig`、日志、PAC 下载与缓存文件 `PacDownloader` / `PacCacheFiles`、JSON 读写 `JsonCodec`。

**共享代码必须保持 C# 5 语法**：Windows 版用系统自带的 csc（.NET Framework 4.8）编译，不支持字符串插值、`?.`、`out var` 等新语法；只在 .NET 10 下需要的代码写在 `#if NET` 分支里（参考 `JsonCodec`）。改动共享代码后，两边都要编译通过：

```powershell
.\build.cmd                                                   # Windows 版
dotnet build mac/ClaudePacProxy.Mac.csproj -c Release         # macOS 版（在 Windows 上也能编译检查）
```

### 编译与测试 macOS 版

需要 .NET 10 SDK。在任何系统上都可以交叉编译：

```bash
dotnet publish mac/ClaudePacProxy.Mac.csproj -c Release -r osx-arm64 -o out/osx-arm64
```

在 macOS 上运行前需要签名（Apple 芯片要求至少有临时签名）：`codesign --force --sign - out/osx-arm64/claude-pac-proxy`。在 Windows 上发布的产物没有签名，可在 Mac 上补签。

没有 Mac 也能测：推到 GitHub 后，`macOS` 工作流会在 macOS 机器上运行 `mac/tests/ci-test.sh`，覆盖 CFNetwork 执行 PAC、代理转发、阻止与缓存兜底、两种接管方式（含用 `sudo` 写托管设置）、**安装真实的 Claude Code CLI 并确认它按接管设置把请求交给本地代理**、launchd 启停与恢复默认。新增功能时请在这个脚本里补上对应的检查。

### macOS 版后续可以做的

- **菜单栏图标 / 托盘界面**：最省事的做法是另写一个小的菜单栏程序（SwiftUI `MenuBarExtra`，或用 Avalonia 在 .NET 里做 `TrayIcon`），只负责显示和点按：状态读数据目录的 `status.json`，各项操作调用 `claude-pac-proxy` 的子命令（`takeover policy on`、`cache off`、`pac set` 等都是非交互的），配置改动后台服务会自动读取。这样不需要改动后台服务。需要管理员权限的托管策略开关，在图形界面里可以改用 `osascript -e 'do shell script "..." with administrator privileges'` 弹出系统密码框代替 `sudo`。
- **桌面版代理策略（`egressProxyUrl`）**：Windows 版写在 `HKCU\SOFTWARE\Policies\Claude`。macOS 上桌面版从受管偏好设置读取（MDM 配置描述文件，或 `/Library/Managed Preferences/<用户名>/` 下的 plist），需要先确认偏好设置的域名和手工写入后桌面版是否认可，再实现 `ITakeoverMechanism`。
- **跟随系统代理设置**：可用 `CFNetworkCopySystemProxySettings` 读出系统的 PAC 地址与开关，对应 Windows 版的「跟随 Windows 代理设置」。
- **签名与公证**：有 Apple 开发者账号的话，在 CI 中用 Developer ID 签名并公证，用户就不用处理隔离标记；也可以做一个 Homebrew tap。
- **Linux**：Claude Code 在 Linux 上读取 `/etc/claude-code/managed-settings.json`，Claude 桌面版读取 `/etc/claude-desktop/managed-settings.json`。Linux 没有系统级 PAC 引擎，需要内嵌 JavaScript 引擎（例如纯 C# 的 Jint）实现 `IRouteResolver`，并补上 `dnsResolve`、`isInNet`、`myIpAddress` 等 PAC 内置函数；可在 Windows 上用同一份 PAC 与 WinHTTP 的结果逐条对比来验证。

### 发布流程

1. 改版本号：`src/AppConstants.cs` 的 `AppVersion`、`mac/ClaudePacProxy.Mac.csproj` 的 `Version`、`mac/src/MacConstants.cs` 的 `MacVersion`。
2. 打标签并推送，例如 `git tag v1.2.0 && git push origin v1.2.0`：`macOS` 工作流会编译、测试并把 macOS 包附加到同名 Release。
3. Windows 版在 Windows 上用 `build.cmd` 编译，打包 zip 后上传到同一个 Release，并更新 `SHA256SUMS.txt`。

## 许可证

[MIT](LICENSE)
