#requires -Version 7.0
<#
.SYNOPSIS
  构建 bbdown-cli 独立发布产物。

.DESCRIPTION
  默认构建自带运行时的单文件可执行程序（PublishAot=false + PublishSingleFile=true），
  无需目标机器安装 .NET 运行时，也不依赖 MSVC C++ 生成工具。
  如目标机器具备 Visual Studio C++ 生成工具（MSVC），可加 -Aot 构建 NativeAOT 单文件。
  -FrameworkDependent 仅用于本地调试验证，需要目标机器安装 .NET 运行时与依赖文件。

.PARAMETER Runtime
  目标 RID，默认 win-x64。

.PARAMETER OutputDir
  输出目录；默认 artifacts/<Runtime>。位于 artifacts/ 下时会先清空旧产物。

.PARAMETER Aot
  尝试 NativeAOT（PublishAot=true）；缺少 MSVC C++ 生成工具时链接会失败。

.PARAMETER FrameworkDependent
  框架依赖发布（非单文件，仅调试/验证）。

.PARAMETER Zip
  额外打包 artifacts/bbdown-cli-<version>-<rid>.zip（含可执行文件与 SHA256SUMS.txt）。

.PARAMETER DotNet
  dotnet 可执行文件路径；默认优先 D:\agent-envs\dotnet-sdk\dotnet.exe，其次 DOTNET_ROOT，再次 PATH。
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$OutputDir = '',
    [switch]$Aot,
    [switch]$FrameworkDependent,
    [switch]$Zip,
    [string]$DotNet = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/BbdownCli/BbdownCli.csproj'
$artifactRoot = Join-Path $root 'artifacts'

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $artifactRoot $Runtime
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $root $OutputDir
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)

if ([string]::IsNullOrWhiteSpace($DotNet)) {
    $candidates = @()
    if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT 'dotnet.exe') }
    if (Test-Path 'D:\agent-envs\dotnet-sdk\dotnet.exe') { $candidates += 'D:\agent-envs\dotnet-sdk\dotnet.exe' }
    $found = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($found) {
        $DotNet = $found
    }
    else {
        $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
        if (-not $cmd) { throw '找不到 dotnet，请用 -DotNet 指定 .NET 11 SDK 的 dotnet 可执行文件' }
        $DotNet = $cmd.Source
    }
}

if ($Aot -and $FrameworkDependent) {
    throw '-Aot 与 -FrameworkDependent 不能同时使用'
}

# 仅清理 artifacts/ 内的旧输出，避免误删用户目录
if ($OutputDir.StartsWith($artifactRoot, [System.StringComparison]::OrdinalIgnoreCase) -and (Test-Path $OutputDir)) {
    Remove-Item -Recurse -Force $OutputDir
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$publishArgs = @('publish', $project, '-c', 'Release', '-r', $Runtime, '-o', $OutputDir)
if ($Aot) {
    $mode = 'native-aot'
    $publishArgs += @('--self-contained', 'true', '-p:PublishAot=true')
}
elseif ($FrameworkDependent) {
    $mode = 'framework-dependent'
    $publishArgs += @('--self-contained', 'false', '-p:PublishAot=false', '-p:PublishSingleFile=false')
}
else {
    $mode = 'self-contained-single-file'
    $publishArgs += @(
        '--self-contained', 'true',
        '-p:PublishAot=false',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:DebugType=None',
        '-p:DebugSymbols=false'
    )
}

Write-Host "dotnet: $DotNet"
Write-Host "mode:   $mode"
Write-Host "rid:    $Runtime"

Push-Location $root
try {
    & $DotNet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        if ($Aot) {
            throw "NativeAOT 发布失败（退出码 $LASTEXITCODE）。Windows 上需要 Visual Studio / Build Tools 的 C++ 生成工具（Desktop development with C++ / MSVC）；没有时可去掉 -Aot 使用默认自包含单文件发布。"
        }

        throw "dotnet publish 失败（退出码 $LASTEXITCODE）"
    }
}
finally {
    Pop-Location
}

$exeName = if ($Runtime.StartsWith('win', [System.StringComparison]::OrdinalIgnoreCase)) { 'bbdown-cli.exe' } else { 'bbdown-cli' }
$exePath = Join-Path $OutputDir $exeName
if (-not (Test-Path $exePath)) {
    throw "发布完成但未找到可执行文件：$exePath"
}

$version = (& $exePath --version | Out-String).Trim()
$sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
$hash = (Get-FileHash $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsPath = Join-Path $OutputDir 'SHA256SUMS.txt'
"$hash  $exeName" | Set-Content -Path $sumsPath -Encoding utf8NoBOM

$zipPath = $null
if ($Zip) {
    $versionNumber = ($version -split '\s+')[-1]
    $zipPath = Join-Path $artifactRoot "bbdown-cli-$versionNumber-$Runtime.zip"
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    Compress-Archive -Path @($exePath, $sumsPath) -DestinationPath $zipPath
}

Write-Host "输出：$exePath"
Write-Host "版本：$version"
Write-Host "大小：$sizeMb MB"
Write-Host "SHA256：$hash"
if ($zipPath) { Write-Host "压缩包：$zipPath" }
