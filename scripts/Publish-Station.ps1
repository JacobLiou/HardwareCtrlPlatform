#Requires -Version 5.1
<#
.SYNOPSIS
    One-click publish of a station app (x86, framework-dependent).

.DESCRIPTION
    Publishes src/<Name>.App as win-x86 (UDL2 COM is 32-bit) into publish/<Name> and
    prints the version from the project's <Version> property.

.EXAMPLE
    .\Publish-Station.ps1 -Name FtthStation
    .\Publish-Station.ps1 -Name FtthStation -Configuration Debug
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Za-z_][A-Za-z0-9_]*$')]
    [string] $Name,

    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$repoRoot = $PSScriptRoot
$project = Join-Path $repoRoot "src/$($Name).App/$($Name).App.csproj"
if (-not (Test-Path $project)) {
    $existing = Get-ChildItem (Join-Path $repoRoot 'src') -Directory |
        Where-Object { Test-Path (Join-Path $_.FullName "$($_.Name).csproj") } |
        ForEach-Object { $_.Name }
    throw "Project not found: $project. Existing station apps: $($existing -join ', ')"
}

# Version from the csproj <Version> property (fallback: parse the file).
$version = $null
try {
    $version = (dotnet msbuild $project -getProperty:Version | Select-Object -First 1)
} catch { }
if (-not $version -or $version -notmatch '^\d+(\.\d+){0,3}$') {
    $version = if (Test-Path $project) {
        ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
    } else { $null }
}
if (-not $version) { $version = '1.0.0' }

$output = Join-Path $repoRoot "publish/$Name"
Write-Host "==> Publishing $Name v$version ($Configuration, win-x86) to $output" -ForegroundColor Cyan

Push-Location $repoRoot
try {
    dotnet publish $project -c $Configuration -r win-x86 --self-contained false -o $output --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
}
finally {
    Pop-Location
}

$exe = Join-Path $output "$($Name).App.exe"
Write-Host ""
Write-Host "Done: $output" -ForegroundColor Green
Write-Host "  Version : $version"
Write-Host "  Entry   : $exe"
Write-Host "  Target  : win-x86, framework-dependent (.NET 8 runtime required on the station PC)"
