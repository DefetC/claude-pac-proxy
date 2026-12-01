@echo off
chcp 65001 >nul
setlocal
rem 使用 Windows 自带的 .NET Framework 4.x C# 编译器构建，无需安装任何 SDK
set "ROOT=%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [失败] 未找到编译器：%CSC%
  exit /b 1
)
rem 程序运行时 exe 被占用，无法覆盖
tasklist /FI "IMAGENAME eq ClaudePacProxy.exe" 2>nul | find /I "ClaudePacProxy.exe" >nul
if not errorlevel 1 (
  echo [失败] ClaudePacProxy.exe 正在运行，请先在托盘菜单中选择“退出”，再重新编译。
  exit /b 1
)
if not exist "%ROOT%bin" mkdir "%ROOT%bin"
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /warn:4 ^
  /win32manifest:"%ROOT%app.manifest" ^
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll ^
  /out:"%ROOT%bin\ClaudePacProxy.exe" "%ROOT%src\*.cs"
if errorlevel 1 (
  echo [失败] 编译出错，请查看上面的错误信息。
  exit /b 1
)
echo [成功] %ROOT%bin\ClaudePacProxy.exe
endlocal
