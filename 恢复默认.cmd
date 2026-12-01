@echo off
chcp 65001 >nul
rem 彻底恢复默认：退出 Claude PAC 代理，清除注册表中的 Claude 托管设置及备份，并让下次启动时不再自动接管 Claude
rem 不会修改 Windows 代理设置
"%~dp0bin\ClaudePacProxy.exe" --restore
