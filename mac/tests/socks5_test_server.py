#!/usr/bin/env python3
"""测试用的最小 SOCKS5 服务器，只用于集成测试。

- 支持“无需认证”的 CONNECT 命令，地址类型支持 IPv4、IPv6、域名。
- 每收到一个连接请求，往日志文件写一行：CONNECT 主机:端口 atyp=地址类型（3 表示域名，由本服务器解析）。
- 加 --require-auth 时拒绝“无需认证”（应答 0xFF），用来测试客户端对带认证代理的处理。
- 连不上目标时应答 0x05（目标拒绝连接）。

用法：python3 socks5_test_server.py <端口> <日志文件> [--require-auth]
作者：Yukun Bo
"""
import asyncio
import socket
import struct
import sys

# 协议版本号：SOCKS5
VERSION = 5
# 认证方式：无需认证
METHOD_NO_AUTH = 0x00
# 认证方式：没有可接受的方式
METHOD_NO_ACCEPTABLE = 0xFF
# 命令：建立 TCP 连接
COMMAND_CONNECT = 0x01
# 地址类型：IPv4
ATYP_IPV4 = 0x01
# 地址类型：域名
ATYP_DOMAIN = 0x03
# 地址类型：IPv6
ATYP_IPV6 = 0x04
# 应答码：成功
REPLY_OK = 0x00
# 应答码：目标拒绝连接
REPLY_REFUSED = 0x05
# 应答码：不支持的命令
REPLY_COMMAND_NOT_SUPPORTED = 0x07
# 应答码：不支持的地址类型
REPLY_ADDRESS_NOT_SUPPORTED = 0x08
# 连接目标的超时时间（秒）
CONNECT_TIMEOUT = 10


def reply(code):
    """生成应答：绑定地址固定写 0.0.0.0:0"""
    return bytes([VERSION, code, 0x00, ATYP_IPV4]) + b"\x00" * 6


async def pipe(reader, writer):
    """单向转发数据，直到读到结束或出错"""
    try:
        while True:
            data = await reader.read(65536)
            if not data:
                break
            writer.write(data)
            await writer.drain()
    except Exception:
        pass
    finally:
        try:
            writer.close()
        except Exception:
            pass


async def read_target(reader, atyp):
    """按地址类型读出目标主机；不支持的类型返回 None"""
    if atyp == ATYP_IPV4:
        return socket.inet_ntop(socket.AF_INET, await reader.readexactly(4))
    if atyp == ATYP_IPV6:
        return socket.inet_ntop(socket.AF_INET6, await reader.readexactly(16))
    if atyp == ATYP_DOMAIN:
        length = (await reader.readexactly(1))[0]
        return (await reader.readexactly(length)).decode("ascii")
    return None


async def handle(reader, writer, log_path, require_auth):
    """处理一个客户端：协商认证方式、读取连接请求、连接目标、双向转发"""
    try:
        version, method_count = await reader.readexactly(2)
        methods = await reader.readexactly(method_count)
        if version != VERSION or require_auth or METHOD_NO_AUTH not in methods:
            writer.write(bytes([VERSION, METHOD_NO_ACCEPTABLE]))
            await writer.drain()
            writer.close()
            return
        writer.write(bytes([VERSION, METHOD_NO_AUTH]))
        await writer.drain()
        _, command, _, atyp = await reader.readexactly(4)
        host = await read_target(reader, atyp)
        if host is None:
            writer.write(reply(REPLY_ADDRESS_NOT_SUPPORTED))
            await writer.drain()
            writer.close()
            return
        port = struct.unpack("!H", await reader.readexactly(2))[0]
        with open(log_path, "a", encoding="utf-8") as log:
            log.write("CONNECT %s:%d atyp=%d\n" % (host, port, atyp))
        if command != COMMAND_CONNECT:
            writer.write(reply(REPLY_COMMAND_NOT_SUPPORTED))
            await writer.drain()
            writer.close()
            return
        try:
            upstream_reader, upstream_writer = await asyncio.wait_for(asyncio.open_connection(host, port), CONNECT_TIMEOUT)
        except Exception:
            writer.write(reply(REPLY_REFUSED))
            await writer.drain()
            writer.close()
            return
        writer.write(reply(REPLY_OK))
        await writer.drain()
        await asyncio.gather(pipe(reader, upstream_writer), pipe(upstream_reader, writer))
    except Exception:
        try:
            writer.close()
        except Exception:
            pass


async def main():
    port = int(sys.argv[1])
    log_path = sys.argv[2]
    require_auth = "--require-auth" in sys.argv[3:]
    server = await asyncio.start_server(lambda r, w: handle(r, w, log_path, require_auth), "127.0.0.1", port)
    async with server:
        await server.serve_forever()


if __name__ == "__main__":
    asyncio.run(main())
