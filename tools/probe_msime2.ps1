# 黑盒采样：依次键入若干拼音串，每个状态截一张图（只观察候选行为，不提交文字）
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W2 {
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

$np = Start-Process notepad -PassThru
Start-Sleep -Milliseconds 1200
[void][W2]::SetForegroundWindow($np.MainWindowHandle)
Start-Sleep -Milliseconds 800

function Press([byte]$vk) {
  [W2]::keybd_event($vk, 0, 0, [IntPtr]::Zero)
  [W2]::keybd_event($vk, 0, 2, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 55
}
function Ctrl([byte]$vk) {
  [W2]::keybd_event(0x11, 0, 0, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 30
  [W2]::keybd_event($vk, 0, 0, [IntPtr]::Zero)
  [W2]::keybd_event($vk, 0, 2, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 30
  [W2]::keybd_event(0x11, 0, 2, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 120
}
function Type-Text([string]$s) { foreach ($ch in $s.ToCharArray()) { Press ([byte][char]([string]$ch).ToUpper()) } }
function Clear-All() { Ctrl 0x41; Press 0x2E; Start-Sleep -Milliseconds 300; Press 0x1B }

$cases = @("wo", "shi", "bj", "xuexi", "jintiantianqi")
$i = 0
foreach ($c in $cases) {
  Clear-All
  Type-Text $c
  Start-Sleep -Milliseconds 900
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.X, $b.Y, 0, 0, $b.Size)
  $out = Join-Path $env:TEMP ("msime_" + $c + ".png")
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
  "shot $c -> $out"
  Press 0x1B   # Esc 取消组合，避免影响下一条
  $i++
}
