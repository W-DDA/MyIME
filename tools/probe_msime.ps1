# 黑盒观测：把微软拼音切到记事本，键入 nihao，抓候选窗口里的候选文本（只读行为，不改系统设置）
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public delegate bool EnumProc(IntPtr h, IntPtr p);
}
"@

function Type-Text([string]$s) {
  foreach ($ch in $s.ToCharArray()) {
    $vk = [byte][char]([string]$ch).ToUpper()
    [W]::keybd_event($vk, 0, 0, [IntPtr]::Zero)
    [W]::keybd_event($vk, 0, 2, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 60
  }
}

$np = Start-Process notepad -PassThru
Start-Sleep -Milliseconds 1200
$h = $np.MainWindowHandle
[void][W]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 600

# WM_INPUTLANGCHANGEREQUEST = 0x50, HKL for 微软拼音 e0200804
[void][W]::SendMessage($h, 0x50, [IntPtr]0xE0200804, [IntPtr]::Zero)
Start-Sleep -Milliseconds 1200

Type-Text "nihao"
Start-Sleep -Milliseconds 1500

# 枚举顶层窗口，挑出候选窗口（类名含 IME / CoreWindow，且属于 ChsIME 进程）
$procs = @{}
Get-Process | ForEach-Object { $procs[$_.Id] = $_.ProcessName }
$found = New-Object System.Collections.ArrayList
$cb = [W+EnumProc]{
  param($hw, $p2)
  $pid2 = 0
  [void][W]::GetWindowThreadProcessId($hw, [ref]$pid2)
  $sb = New-Object System.Text.StringBuilder 256
  [void][W]::GetClassName($hw, $sb, 256)
  $cls = $sb.ToString()
  if ($cls -match "IME|CoreWindow|ChsIME" -or $procs[$pid2] -match "ChsIME") {
    [void]$found.Add("$hw|$pid2|$($procs[$pid2])|$cls")
  }
  return $true
}
[void][W]::EnumWindows($cb, [IntPtr]::Zero)
"窗口扫描："
$found | ForEach-Object { "  $_" }

# UIA 抓候选窗口文本
$root = [System.Windows.Automation.AutomationElement]::RootElement
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, "IME")
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
"IME 类窗口数=$($wins.Count)"
foreach ($w in $wins) {
  $texts = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($t in $texts) {
    $n = $t.Current.Name
    if ($n) { "  [" + $t.Current.ControlType.ProgrammaticName + "] " + $n }
  }
}

# 截屏留证
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.X, $b.Y, 0, 0, $b.Size)
$out = Join-Path $env:TEMP "msime_candidates.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
"截图：$out"
