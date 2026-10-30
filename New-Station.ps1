#Requires -Version 5.1
<#
.SYNOPSIS
    Scaffold a new station app from the Station.App template.

.DESCRIPTION
    Copies src/Station.App (bin/obj excluded) to src/<Name>.App, renames the namespace /
    assembly to <Name>.App, stamps the station id / display name, adds the project to
    HardwareCtrlPlatform.sln and builds it once to verify. Project references keep working
    because the new station lives at the same directory depth as the template.

.EXAMPLE
    .\New-Station.ps1 -Name FtthStation

.NOTES
    Afterwards: edit TemplateStationWorkflow.ExecuteAsync into your real flow and
    Devices/Tags/Alarms in appsettings.json.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Za-z_][A-Za-z0-9_]*$')]
    [string] $Name,

    [string] $TemplateDir = "src/Station.App",

    [switch] $SkipBuild
)

$ErrorActionPreference = 'Stop'

$repoRoot = $PSScriptRoot
$solution = Join-Path $repoRoot 'HardwareCtrlPlatform.sln'
$template = Join-Path $repoRoot $TemplateDir
$target = Join-Path $repoRoot "src/$($Name).App"
$projectName = "$($Name).App"

if (-not (Test-Path $solution)) { throw "Solution not found: $solution" }
if (-not (Test-Path $template)) { throw "Template not found: $template" }
if (Test-Path $target) { throw "Target already exists: $target" }

Write-Host "==> Creating $projectName from $TemplateDir" -ForegroundColor Cyan

# 1) Copy everything except build outputs (robocopy: 0-7 = success, >=8 = failure).
robocopy $template $target /E /XD bin obj /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE" }
$global:LASTEXITCODE = 0

# 2) Rename the project file.
Rename-Item (Join-Path $target 'Station.App.csproj') "$projectName.csproj"

# 3) Rewrite namespaces / assembly identity / station identity in text files.
#    Use .NET IO APIs: UTF-8 without BOM, and no newline rewriting (Set-Content in
#    Windows PowerShell 5.1 would re-encode non-ASCII characters as ANSI).
$extensions = @('.cs', '.xaml', '.csproj', '.json', '.manifest', '.config')
Get-ChildItem $target -Recurse -File |
    Where-Object { $extensions -contains $_.Extension } |
    ForEach-Object {
        $content = [System.IO.File]::ReadAllText($_.FullName)
        $updated = $content -replace 'Station\.App', $projectName
        $updated = $updated -replace 'Station Template', $Name
        $updated = $updated -replace 'ST-TEMPLATE-01', "ST-$($Name.ToUpperInvariant())"
        if ($updated -ne $content) {
            [System.IO.File]::WriteAllText($_.FullName, $updated)
        }
    }

# 4) Add to the solution (same 'src' solution folder as the template).
Push-Location $repoRoot
try {
    dotnet sln $solution add (Join-Path $target "$projectName.csproj") --solution-folder src
    if ($LASTEXITCODE -ne 0) { throw "dotnet sln add failed" }

    if (-not $SkipBuild) {
        Write-Host "==> Build verification" -ForegroundColor Cyan
        dotnet build (Join-Path $target "$projectName.csproj") --nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $projectName" }
    }
}
finally {
    Pop-Location
}

Write-Host ""
Write-Host "Done. Station created at src/$projectName" -ForegroundColor Green
Write-Host "Next steps:"
Write-Host "  1. Edit src/$projectName/Workflow/TemplateStationWorkflow.cs -> your real flow"
Write-Host "  2. Adjust Devices / Tags / Alarms in src/$projectName/appsettings.json"
Write-Host "  3. Run:      dotnet run --project src/$projectName"
Write-Host "  4. Publish:  .\Publish-Station.ps1 -Name $Name"
