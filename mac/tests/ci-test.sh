#!/usr/bin/env bash
# macOS 集成测试：在 GitHub Actions 的 macOS 机器上实际运行 claude-pac-proxy，覆盖
#   CFNetwork 执行 PAC、本地代理转发、PAC 走不通时阻止、SOCKS5 上游代理、本地缓存兜底、两种接管方式、
#   Claude Code CLI 端到端（确认它真的按接管设置把请求交给本地代理）、launchd 后台服务、恢复默认。
# 用法：bash mac/tests/ci-test.sh <claude-pac-proxy 可执行文件>
# 作者：Yukun Bo
set -u

BIN="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
WORK="$(mktemp -d)"
export CLAUDE_PAC_PROXY_DATA_DIR="${WORK}/data"
export CLAUDE_CONFIG_DIR="${WORK}/claude"
export NO_COLOR=1
unset HTTPS_PROXY HTTP_PROXY https_proxy http_proxy ALL_PROXY all_proxy NO_PROXY no_proxy
mkdir -p "${CLAUDE_CONFIG_DIR}" "${WORK}/www"

# 本地代理端口（默认配置）与测试用 PAC 服务端口
PROXY_PORT=18080
PAC_PORT=18970
PAC_URL="http://127.0.0.1:${PAC_PORT}/proxy.pac"
# 测试用 SOCKS5 服务端口：无需认证、要求认证
SOCKS_PORT=18971
SOCKS_AUTH_PORT=18972
SOCKS_LOG="${WORK}/socks5.log"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
FAILS=0
DAEMON_PID=""
PAC_PID=""
SOCKS_PIDS=""

pass() { echo "✅ $1"; }
fail() { echo "❌ $1"; FAILS=$((FAILS + 1)); }
section() { echo; echo "==================== $1 ===================="; }

# 断言：输出包含指定文字
expect_contains() {
  local desc="$1" text="$2" needle="$3"
  if grep -qF -- "${needle}" <<<"${text}"; then pass "${desc}"; else fail "${desc}（期望包含：${needle}）"; echo "----- 实际输出 -----"; echo "${text}"; echo "--------------------"; fi
}

# 断言：两个值相等
expect_equal() {
  local desc="$1" actual="$2" expected="$3"
  if [ "${actual}" = "${expected}" ]; then pass "${desc}"; else fail "${desc}（期望 ${expected}，实际 ${actual}）"; fi
}

# 今天的日志文件
log_file() { echo "${CLAUDE_PAC_PROXY_DATA_DIR}/logs/proxy-$(date +%Y%m%d).log"; }

# 日志从第 N 行之后的新内容
log_since() { tail -n +"$(( $1 + 1 ))" "$(log_file)" 2>/dev/null || true; }
log_lines() { wc -l < "$(log_file)" 2>/dev/null | tr -d ' ' || echo 0; }

# 等待端口可连接（或不可连接）
wait_port() {
  local want="$1" i
  for i in $(seq 1 50); do
    if nc -z 127.0.0.1 "${PROXY_PORT}" 2>/dev/null; then [ "${want}" = up ] && return 0; else [ "${want}" = down ] && return 0; fi
    sleep 0.2
  done
  return 1
}

start_pac_server() {
  python3 -m http.server "${PAC_PORT}" --bind 127.0.0.1 --directory "${WORK}/www" >/dev/null 2>&1 &
  PAC_PID=$!
  local i
  for i in $(seq 1 50); do curl -s -o /dev/null "${PAC_URL}" && return 0; sleep 0.2; done
  return 1
}

stop_pac_server() { [ -n "${PAC_PID}" ] && kill "${PAC_PID}" 2>/dev/null; wait "${PAC_PID}" 2>/dev/null; PAC_PID=""; }

# 启动两个测试用 SOCKS5 服务：一个无需认证（记录每个连接请求），一个要求认证
start_socks_servers() {
  : >"${SOCKS_LOG}"
  python3 "${SCRIPT_DIR}/socks5_test_server.py" "${SOCKS_PORT}" "${SOCKS_LOG}" >/dev/null 2>&1 &
  SOCKS_PIDS="$!"
  python3 "${SCRIPT_DIR}/socks5_test_server.py" "${SOCKS_AUTH_PORT}" "${WORK}/socks5-auth.log" --require-auth >/dev/null 2>&1 &
  SOCKS_PIDS="${SOCKS_PIDS} $!"
  local i
  for i in $(seq 1 50); do nc -z 127.0.0.1 "${SOCKS_PORT}" 2>/dev/null && nc -z 127.0.0.1 "${SOCKS_AUTH_PORT}" 2>/dev/null && return 0; sleep 0.2; done
  return 1
}

stop_socks_servers() { local p; for p in ${SOCKS_PIDS}; do kill "${p}" 2>/dev/null; wait "${p}" 2>/dev/null; done; SOCKS_PIDS=""; }

# SOCKS5 服务日志从第 N 行之后的新内容
socks_log_lines() { wc -l < "${SOCKS_LOG}" 2>/dev/null | tr -d ' ' || echo 0; }
socks_log_since() { tail -n +"$(( $1 + 1 ))" "${SOCKS_LOG}" 2>/dev/null || true; }

start_daemon() {
  "${BIN}" run >>"${WORK}/daemon.out" 2>&1 &
  DAEMON_PID=$!
  wait_port up
}

stop_daemon() {
  [ -n "${DAEMON_PID}" ] && kill -TERM "${DAEMON_PID}" 2>/dev/null
  wait "${DAEMON_PID}" 2>/dev/null
  DAEMON_PID=""
  wait_port down
}

# 经本地代理访问 https 地址，输出“状态码/CONNECT状态码”
via_proxy() { curl -s -o /dev/null --max-time 20 -x "http://127.0.0.1:${PROXY_PORT}" -w '%{http_code}/%{http_connect}' "$1"; }

# 用干净环境运行 Claude Code CLI（不继承任何代理变量），超时 90 秒
run_claude() {
  env -i HOME="${HOME}" PATH="${PATH}" USER="${USER:-runner}" CLAUDE_CONFIG_DIR="${CLAUDE_CONFIG_DIR}" \
    ANTHROPIC_API_KEY="sk-ant-api03-ci-dummy-key" \
    perl -e 'alarm shift; exec @ARGV' 90 claude -p "reply with ok" --max-turns 1 >"${WORK}/claude.out" 2>&1 || true
}

cleanup() {
  stop_daemon >/dev/null 2>&1
  stop_pac_server >/dev/null 2>&1
  stop_socks_servers >/dev/null 2>&1
  "${BIN}" restore --yes >/dev/null 2>&1 || true
}
trap cleanup EXIT

cat >"${WORK}/www/proxy.pac" <<'EOF'
function FindProxyForURL(url, host) {
  if (host == "example.com" || dnsDomainIs(host, ".example.com")) return "DIRECT";
  if (host == "blocked.example.net") return "PROXY 127.0.0.1:9";
  if (host == "multi.example.org") return "PROXY 10.255.255.1:3128; PROXY 10.255.255.2:8080; DIRECT";
  if (host == "www.example.org") return "SOCKS5 127.0.0.1:18971";
  if (host == "www.example.net") return "SOCKS 127.0.0.1:18971";
  if (host == "socks4.example.org") return "SOCKS4 127.0.0.1:18971";
  if (host == "socks-lower.example.org") return "socks5 127.0.0.1:18971";
  if (host == "socks-dead.example.org") return "SOCKS5 127.0.0.1:9";
  if (host == "socks-auth.example.org") return "SOCKS5 127.0.0.1:18972";
  if (host == "socks-then-direct.example.org") return "SOCKS5 127.0.0.1:9; DIRECT";
  if (host == "bogus.example.org") return "BOGUS 1.2.3.4:9";
  if (shExpMatch(host, "*.anthropic.com") || host == "claude.ai") return "DIRECT";
  return "DIRECT";
}
EOF

section "基础"
expect_contains "version" "$("${BIN}" version)" "claude-pac-proxy 1.2.0"
start_pac_server || fail "测试用 PAC 服务没有启动"

section "设置与测试 PAC 地址（CFNetwork 执行 PAC）"
OUT="$("${BIN}" pac set "${PAC_URL}" 2>&1)"
expect_contains "pac set 先测试再保存" "${OUT}" "可以使用"
OUT="$("${BIN}" pac test 2>&1)"
expect_contains "pac test 演示判定结果" "${OUT}" "https://api.anthropic.com/ → DIRECT"
expect_contains "resolve：DIRECT" "$("${BIN}" resolve https://www.example.com/ 2>&1)" "固定PAC → DIRECT"
expect_contains "resolve：单个代理" "$("${BIN}" resolve https://blocked.example.net/ 2>&1)" "固定PAC → PROXY 127.0.0.1:9"
expect_contains "resolve：多个候选与 DIRECT" "$("${BIN}" resolve https://multi.example.org/ 2>&1)" "PROXY 10.255.255.1:3128; PROXY 10.255.255.2:8080; DIRECT"
if ls "${CLAUDE_PAC_PROXY_DATA_DIR}"/pac-cache/*.pac >/dev/null 2>&1; then pass "下载成功后保存了本地缓存"; else fail "没有保存本地缓存"; fi

section "后台服务与本地代理"
start_daemon && pass "后台服务（前台运行 run）已监听 ${PROXY_PORT}" || fail "后台服务没有监听端口"
sleep 3
expect_contains "status 显示运行中" "$("${BIN}" status 2>&1)" "后台服务运行中"
expect_equal "经本地代理访问 DIRECT 网站" "$(via_proxy https://www.example.com/)" "200/200"
expect_contains "日志记录判定来源" "$(cat "$(log_file)")" "CONNECT www.example.com:443 | 判定：固定PAC → DIRECT"

section "PAC 走不通时阻止"
expect_equal "PAC 给的代理都连不上 → 503" "$(via_proxy https://blocked.example.net/ | cut -d/ -f2)" "503"
expect_contains "日志记录已阻止" "$(cat "$(log_file)")" "已阻止（PAC 走不通时不直连）"
"${BIN}" block off >/dev/null; sleep 3
CODE="$(via_proxy https://blocked.example.net/ | cut -d/ -f2)"
if [ "${CODE}" != "503" ]; then pass "关闭阻止后改为兜底直连（CONNECT ${CODE}，不是 503）"; else fail "关闭阻止后仍返回 503"; fi
"${BIN}" block on >/dev/null; sleep 3
expect_contains "status 显示阻止次数" "$("${BIN}" status 2>&1)" "阻止"
if grep -qF "显示系统通知失败" "$(log_file)"; then fail "阻止提醒的系统通知调用失败"; else pass "阻止提醒的系统通知调用成功"; fi

section "SOCKS 代理"
start_socks_servers && pass "测试用 SOCKS5 服务已启动" || fail "测试用 SOCKS5 服务没有启动"
expect_contains "resolve：SOCKS5 写法" "$("${BIN}" resolve https://www.example.org/ 2>&1)" "固定PAC → SOCKS5 127.0.0.1:${SOCKS_PORT}"
expect_contains "resolve：SOCKS 写法" "$("${BIN}" resolve https://www.example.net/ 2>&1)" "固定PAC → SOCKS5 127.0.0.1:${SOCKS_PORT}"
expect_contains "resolve：SOCKS4 写法（按 SOCKS5 连接）" "$("${BIN}" resolve https://socks4.example.org/ 2>&1)" "固定PAC → SOCKS5 127.0.0.1:${SOCKS_PORT}"
expect_contains "resolve：小写 socks5 写法" "$("${BIN}" resolve https://socks-lower.example.org/ 2>&1)" "固定PAC → SOCKS5 127.0.0.1:${SOCKS_PORT}"
expect_contains "resolve：SOCKS 之后的 DIRECT 保留" "$("${BIN}" resolve https://socks-then-direct.example.org/ 2>&1)" "SOCKS5 127.0.0.1:9; DIRECT"
expect_contains "resolve：只有不认得的写法 → 没有可用路线" "$("${BIN}" resolve https://bogus.example.org/ 2>&1)" "没有给出本程序能用的路线"
START=$(socks_log_lines)
expect_equal "经 SOCKS5 代理访问 HTTPS（隧道）" "$(via_proxy https://www.example.org/)" "200/200"
expect_contains "SOCKS5 服务收到域名形式的目标（由代理解析）" "$(socks_log_since "${START}")" "CONNECT www.example.org:443 atyp=3"
START=$(socks_log_lines)
CODE="$(curl -s -o /dev/null --max-time 20 -x "http://127.0.0.1:${PROXY_PORT}" -w '%{http_code}' http://www.example.org/)"
expect_equal "经 SOCKS5 代理访问普通 HTTP" "${CODE}" "200"
expect_contains "SOCKS5 服务收到 80 端口的目标" "$(socks_log_since "${START}")" "CONNECT www.example.org:80 atyp=3"
expect_equal "PAC 的 SOCKS 写法同样可用" "$(via_proxy https://www.example.net/)" "200/200"
expect_equal "SOCKS 代理连不上 → 503" "$(via_proxy https://socks-dead.example.org/ | cut -d/ -f2)" "503"
expect_equal "SOCKS 代理要求认证 → 503" "$(via_proxy https://socks-auth.example.org/ | cut -d/ -f2)" "503"
expect_contains "日志说明 SOCKS 代理要求认证" "$(cat "$(log_file)")" "SOCKS5 代理要求认证"
expect_equal "只有不认得的写法 + 开启阻止 → 503（不悄悄直连）" "$(via_proxy https://bogus.example.org/ | cut -d/ -f2)" "503"
expect_contains "日志记录没有可用路线而阻止" "$(cat "$(log_file)")" "没有给出本程序能用的路线"
stop_socks_servers

section "本地缓存兜底"
stop_daemon; stop_pac_server
start_daemon
expect_equal "PAC 地址下载不到时用缓存，DIRECT 照常可用" "$(via_proxy https://www.example.com/)" "200/200"
expect_contains "日志记录改用缓存" "$(cat "$(log_file)")" "已改用本地缓存"
"${BIN}" cache off >/dev/null; sleep 3
expect_equal "关闭缓存且 PAC 下载不到 → 503" "$(via_proxy https://www.example.com/ | cut -d/ -f2)" "503"
"${BIN}" cache on >/dev/null
start_pac_server || fail "测试用 PAC 服务没有重新启动"
sleep 3

section "安装 Claude Code CLI"
if ! command -v claude >/dev/null 2>&1; then npm install -g @anthropic-ai/claude-code >/dev/null 2>&1; fi
if command -v claude >/dev/null 2>&1; then pass "Claude Code CLI：$(claude --version 2>/dev/null | head -1)"; else fail "没有装上 Claude Code CLI"; fi

section "接管方式二：CLI 用户设置"
OUT="$("${BIN}" takeover cli on 2>&1)"
expect_contains "takeover cli on" "${OUT}" "已接管 Claude Code CLI"
expect_contains "settings.json 指向本地代理" "$(cat "${CLAUDE_CONFIG_DIR}/settings.json")" "http://127.0.0.1:${PROXY_PORT}"
START=$(log_lines); run_claude
expect_contains "Claude Code CLI 经本地代理访问 Anthropic（CLI 用户设置）" "$(log_since "${START}")" "CONNECT api.anthropic.com:443"
"${BIN}" takeover cli off >/dev/null
START=$(log_lines); run_claude
if grep -qF "CONNECT api.anthropic.com:443" <<<"$(log_since "${START}")"; then fail "关闭 CLI 用户设置后 CLI 仍经过本地代理"; else pass "关闭 CLI 用户设置后 CLI 不再经过本地代理"; fi

section "接管方式一：托管策略（sudo）"
OUT="$("${BIN}" takeover policy on 2>&1 </dev/null)"
expect_contains "takeover policy on" "${OUT}" "已接管 Claude Code（托管策略）"
expect_contains "托管设置文件指向本地代理" "$(cat "/Library/Application Support/ClaudeCode/managed-settings.json" 2>&1)" "http://127.0.0.1:${PROXY_PORT}"
expect_contains "takeover 显示已生效" "$("${BIN}" takeover 2>&1)" "托管策略 已生效"
START=$(log_lines); run_claude
expect_contains "Claude Code CLI 经本地代理访问 Anthropic（托管策略）" "$(log_since "${START}")" "CONNECT api.anthropic.com:443"
"${BIN}" takeover policy off >/dev/null 2>&1 </dev/null
if [ -f "/Library/Application Support/ClaudeCode/managed-settings.json" ]; then fail "关闭托管策略后文件仍存在（原本不存在）"; else pass "关闭托管策略后按原样删除了文件"; fi

section "交互菜单（非交互环境下显示一次后退出）"
expect_contains "菜单包含接管选项" "$("${BIN}" menu </dev/null 2>&1)" "接管 Claude Code（托管策略"

section "launchd 后台服务"
stop_daemon
"${BIN}" autostart on >/dev/null
expect_contains "plist 开启 RunAtLoad" "$(cat "${HOME}/Library/LaunchAgents/io.github.defetc.claude-pac-proxy.plist" 2>&1)" "<true/>"
OUT="$("${BIN}" start 2>&1)"
if grep -qF "已启动后台服务" <<<"${OUT}"; then
  pass "launchd 启动后台服务"
  expect_equal "launchd 启动的服务可用" "$(via_proxy https://www.example.com/)" "200/200"
  OUT="$("${BIN}" stop 2>&1)"
  expect_contains "launchd 停止后台服务" "${OUT}" "后台服务已停止"
else
  fail "launchd 启动后台服务失败"
  echo "${OUT}"
  cat "${CLAUDE_PAC_PROXY_DATA_DIR}/logs/launchd.log" 2>/dev/null || true
fi

section "恢复默认"
"${BIN}" takeover cli on >/dev/null 2>&1
expect_contains "restore --yes" "$("${BIN}" restore --yes 2>&1 </dev/null)" "已恢复默认"
if [ -f "${HOME}/Library/LaunchAgents/io.github.defetc.claude-pac-proxy.plist" ]; then fail "恢复默认后 plist 仍存在"; else pass "恢复默认删除了 plist"; fi
expect_contains "恢复默认后两种接管都未开启" "$("${BIN}" takeover 2>&1)" "CLI 设置 未开启"

section "结果"
if [ "${FAILS}" -gt 0 ]; then
  echo "失败 ${FAILS} 项。后台服务输出："
  cat "${WORK}/daemon.out" 2>/dev/null || true
  echo "----- 日志 -----"
  cat "$(log_file)" 2>/dev/null || true
  echo "----- Claude Code 输出 -----"
  cat "${WORK}/claude.out" 2>/dev/null || true
  exit 1
fi
echo "全部通过"
