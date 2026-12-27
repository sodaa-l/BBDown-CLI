#requires -Version 7.0
<#
.SYNOPSIS
  把已构建的 bbdown-cli 单文件可执行程序复制到本地安装目录。

.DESCRIPTION
  仅复制可执行文件，不修改系统/用户 PATH，不写入任何运行时配置文件。
  安装目录可以只读：程序不会读取或写入程序目录下的 BBDown.data、BBDown.config、BBDown.archives、qrcode.png。
#>
[CmdletBinding()]
param(
    [string]$ExePath = '',
    [string]$InstallDir = '',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $root 'artifacts/win-x64/bbdown-cli.exe'
}
if (-not (Test-Path $ExePath)) {
    throw "找不到构建产物：$ExePath。请先运行 pwsh scripts/build-release.ps1 -Runtime win-x64"
}
$ExePath = [System.IO.Path]::GetFullPath($ExePath)

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $base = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { $HOME }
    $InstallDir = Join-Path $base 'Programs/bbdown-cli'
}
$InstallDir = [System.IO.Path]::GetFullPath($InstallDir)
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

$fileName = Split-Path -Leaf $ExePath
$dest = Join-Path $InstallDir $fileName
if ((Test-Path $dest) -and -not $Force) {
    throw "目标已存在：$dest（加 -Force 覆盖）"
}

Copy-Item -Path $ExePath -Destination $dest -Force
Write-Host "已安装：$dest"
Write-Host "安装目录可保持只读；本脚本不会修改 PATH。"
Write-Host "如 $InstallDir 尚未在 PATH 中，请手动加入 PATH 后再运行 `bbdown-cli --version`。"
