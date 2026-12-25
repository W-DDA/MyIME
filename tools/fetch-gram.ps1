# 下载 MyIME 使用的语法模型（librime-octagram 的 .gram 文件）。
#
# 这个模型是 366 MB 的二进制语言模型，属于数据资产，不进 git。
# 换机器或重装后跑一次本脚本即可恢复；已存在且大小正确时直接跳过。
#
# 用法：
#   pwsh -File tools\fetch-gram.ps1          # 装到 %APPDATA%\MyIME\rime
#   pwsh -File tools\fetch-gram.ps1 -Force   # 强制重新下载

param(
    [switch]$Force
)

$ErrorActionPreference = "Stop"

# 万象拼音的 LTS 简体语法模型。训练语料与词库配套，
# 是 Rime 生态里目前与 octagram 配合效果最好的开放模型。
$assetName = "wanxiang-lts-zh-hans.gram"
$expectedSize = 383997996
$mirror = "https://ghfast.top/https://github.com/amzxyz/rime-wanxiang-data/releases/download/LTS/$assetName"
$direct = "https://github.com/amzxyz/rime-wanxiang-data/releases/download/LTS/$assetName"

$destDir = Join-Path $env:APPDATA "MyIME\rime"
$dest = Join-Path $destDir $assetName

if (-not (Test-Path -LiteralPath $destDir)) {
    New-Item -ItemType Directory -Path $destDir | Out-Null
}

if ((Test-Path -LiteralPath $dest) -and -not $Force) {
    $len = (Get-Item -LiteralPath $dest).Length
    if ($len -eq $expectedSize) {
        Write-Output "已存在且大小正确：$dest"
        exit 0
    }
    Write-Output "已存在但大小不对（$len / $expectedSize），重新下载"
    Remove-Item -LiteralPath $dest -Force
}

foreach ($url in @($mirror, $direct)) {
    Write-Output "下载：$url"
    # -C - 支持断点续传，网络中断后再跑一次不会从头开始
    curl.exe -L -C - --max-time 1800 -o $dest $url
    if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $dest)) {
        $len = (Get-Item -LiteralPath $dest).Length
        if ($len -eq $expectedSize) {
            Write-Output "完成：$dest（$([math]::Round($len / 1MB, 1)) MB）"
            exit 0
        }
        Write-Output "大小不符（$len / $expectedSize），换下一个源"
        Remove-Item -LiteralPath $dest -Force
    }
}

Write-Error "下载失败：$assetName。请手动下载后放到 $destDir"
exit 1
