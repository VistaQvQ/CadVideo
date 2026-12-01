#requires -Version 5.1
<#
  CadVideo 构建脚本（Windows，需 .NET SDK 8 或更高）。
  同时构建 AutoCAD 2020 / 2021-2024 / 2025-2026 / 2027 四个目标。
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'src/CadVideo.csproj'

Write-Host "Building CadVideo ($Configuration)..."
dotnet build $project -c $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "Build outputs:"
Get-ChildItem -Path (Join-Path $root "src/bin/$Configuration") -Recurse -Filter 'CadVideo.dll' |
    ForEach-Object { Write-Host "  $($_.FullName)" }

Write-Host ""
Write-Host "Load the DLL matching your AutoCAD version with APPLOAD / NETLOAD, then type VIDEOLOAD."
