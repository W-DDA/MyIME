@echo off
REM ============================================================
REM  MyIME TSF text service — register (user-level, HKCU)
REM
REM  WARNING: once registered, this service appears in the system IME list.
REM  It is currently a Phase 1 skeleton (swallows no keys, does no composing), default Enable=0,
REM  so it will not affect existing input. Run this script only once the implementation is mature.
REM  Use unregister.bat to unregister / roll back at any time.
REM ============================================================
setlocal
cd /d "%~dp0..\..\build"

if not exist ImeTs.dll (
    echo [错误] 未找到 build\ImeTs.dll，请先编译。
    exit /b 1
)

regsvr32 /s ImeTs.dll
if %errorlevel% equ 0 (
    echo 已注册 ImeTs.dll。服务 CLSID 已写入 HKCU\Software\Classes\CLSID 和 CTF\TIPs。
    echo 提示：可在"设置-时间和语言-语言和区域"中添加 MyIME 输入法。
) else (
    echo 注册失败，请检查 regsvr32 是否可用。
)
endlocal
