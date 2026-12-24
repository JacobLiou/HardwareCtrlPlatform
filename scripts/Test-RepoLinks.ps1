[CmdletBinding()]
param(
    [string]$Root
)

$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
}

$rootPath = [System.IO.Path]::GetFullPath($Root)
$rootPrefix = $rootPath.TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
$excludedPath = [regex]'[\\/](?:\.git|\.agent|\.cursor[\\/]plans|bin|obj|publish|TestResults|runtime-data)(?:[\\/]|$)'
$linkPattern = [regex]'\[[^\]]*\]\((?<target>[^)]+)\)'
$markdownFiles = Get-ChildItem -LiteralPath $rootPath -Recurse -File -Filter '*.md' |
    Where-Object { $_.FullName -notmatch $excludedPath }
$errors = [System.Collections.Generic.List[string]]::new()
$checkedLinks = 0

foreach ($file in $markdownFiles) {
    $relativeFile = [System.IO.Path]::GetRelativePath($rootPath, $file.FullName)
    $lineNumber = 0

    foreach ($line in Get-Content -LiteralPath $file.FullName -Encoding UTF8) {
        $lineNumber++

        foreach ($match in $linkPattern.Matches($line)) {
            $target = $match.Groups['target'].Value.Trim()
            if ($target.StartsWith('<') -and $target.EndsWith('>')) {
                $target = $target.Substring(1, $target.Length - 2)
            }

            $target = [regex]::Replace($target, '\s+"[^"]*"$', '').Trim()
            if (-not $target -or $target.StartsWith('#')) {
                continue
            }

            if ($target.StartsWith('http://', [StringComparison]::OrdinalIgnoreCase) -or
                $target.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase) -or
                $target.StartsWith('mailto:', [StringComparison]::OrdinalIgnoreCase) -or
                $target.StartsWith('tel:', [StringComparison]::OrdinalIgnoreCase) -or
                $target.StartsWith('data:', [StringComparison]::OrdinalIgnoreCase) -or
                $target.StartsWith('file:', [StringComparison]::OrdinalIgnoreCase)) {
                continue
            }

            $fragmentIndex = $target.IndexOf('#')
            if ($fragmentIndex -ge 0) {
                $target = $target.Substring(0, $fragmentIndex)
            }

            if (-not $target) {
                continue
            }

            $target = [Uri]::UnescapeDataString($target)
            $checkedLinks++

            if ($target.StartsWith('/') -or $target.StartsWith('\')) {
                $targetPath = Join-Path $rootPath $target.TrimStart('/', '\')
            }
            elseif ([System.IO.Path]::IsPathRooted($target)) {
                $errors.Add("${relativeFile}:${lineNumber}: absolute local path is not portable: $target")
                continue
            }
            else {
                $targetPath = Join-Path $file.DirectoryName $target
            }

            $fullTargetPath = [System.IO.Path]::GetFullPath($targetPath)
            $isInsideRepo = $fullTargetPath.Equals($rootPath, [StringComparison]::OrdinalIgnoreCase) -or
                $fullTargetPath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)

            if (-not $isInsideRepo) {
                $errors.Add("${relativeFile}:${lineNumber}: target escapes repository: $target")
                continue
            }

            if (-not (Test-Path -LiteralPath $fullTargetPath)) {
                $errors.Add("${relativeFile}:${lineNumber}: missing target: $target")
            }
        }
    }
}

if ($errors.Count -gt 0) {
    foreach ($error in $errors) {
        Write-Host "ERROR $error"
    }

    throw "Repository link check failed with $($errors.Count) error(s)."
}

Write-Host "Repository link check passed: $checkedLinks local link(s) in $($markdownFiles.Count) Markdown file(s)."
