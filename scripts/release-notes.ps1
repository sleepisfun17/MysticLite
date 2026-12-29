# Writes the release notes for one version: its CHANGELOG.md section, update notes, and the zip SHA-256.
# Used by .github/workflows/release.yml; run locally to preview: pwsh scripts/release-notes.ps1 -Version 1.0.0
param([Parameter(Mandatory)][string]$Version, [string]$ZipPath)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$lines = Get-Content (Join-Path $repo 'CHANGELOG.md')
$start = [Array]::FindIndex($lines, [Predicate[string]]{ param($l) $l -eq "## [$Version]" })
if ($start -lt 0) { throw "CHANGELOG.md has no '## [$Version]' section." }
$end = [Array]::FindIndex($lines, $start + 1, [Predicate[string]]{ param($l) $l -like '## *' })
if ($end -lt 0) { $end = $lines.Count }
$section = ($lines[($start + 1)..($end - 1)] -join "`n").Trim()
$name = "MysticLite-$Version-win-x64.zip"
$out = @(
    $section
    ''
    "**Updating:** click **Update now** in Settings > Updates (or the tray menu) to download, verify SHA-256, and restart MysticLite while keeping your config. For a fresh install, extract ``$name`` to ``C:\Program Files\MysticLite``."
    ''
    '**Requirements:** Windows 10/11 (64-bit) with .NET 10 Desktop Runtime (and PawnIO for RAM RGB).'
    ''
    'See [CHANGELOG.md](https://github.com/sleepisfun17/MysticLite/blob/main/CHANGELOG.md) for earlier releases.'
)
if ($ZipPath) {
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $ZipPath).Hash.ToLowerInvariant()
    $out += @('', "SHA-256 of ``$name``: ``$hash``")
}
$out -join "`n"
