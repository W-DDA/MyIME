@echo off
REM ============================================================
REM  MyIME TSF text service — unregister / rollback (user-level, HKCU)
REM ============================================================
setlocal
cd /d "%~dp0..\..\build"

if not exist ImeTs.dll (
    echo [提示] 未找到 build\ImeTs.dll，尝试直接清理注册表。
)

regsvr32 /s /u ImeTs.dll
if %errorlevel% equ 0 (
    echo 已反注册 ImeTs.dll 并清理 CLSID / CTF 注册项。
    echo 如果系统输入法列表仍显示 MyIME，请重启或注销一次。
) else (
    echo 反注册完成（或 DLL 已不存在，注册表项已由 DllUnregisterServer 清理）。
)
endlocal
