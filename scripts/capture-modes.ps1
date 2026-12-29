<#
Capture which bytes MSI Center writes for each Mystic Light mode (read-only; never writes to the board).

How to use:
  1. Run this script (scripts\capture-modes.bat). Leave it running.
  2. In MSI Center > Mystic Light, set a mode (e.g. "Flash"), wait ~3 seconds.
  3. Press ENTER in this window, type what you just set (e.g. "Flash, red, speed mid"), press ENTER again.
  4. Repeat for every mode / speed / brightness you care about. Type "q" as the label to finish.
Output: a merged report next to this script's parent folder (capture-report-*.txt). Send me that file.
#>
param(
    [int]$Seconds = 1800,
    [string]$Exe
)

$root = Split-Path -Parent $PSScriptRoot
if (-not $Exe) {
    foreach ($c in @("$root\Publish\MysticLite.exe", "$root\bin\Release\net10.0-windows\MysticLite.exe", "$root\bin\Debug\net10.0-windows\MysticLite.exe")) {
        if (Test-Path $c) { $Exe = $c; break }
    }
}
if (-not $Exe -or -not (Test-Path $Exe)) { Write-Host "MysticLite.exe not found. Run scripts\build_and_publish.bat first." -ForegroundColor Red; exit 1 }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$capFile = Join-Path $env:TEMP "mysticlite-capture-$stamp.txt"
$labelFile = Join-Path $env:TEMP "mysticlite-labels-$stamp.txt"
$report = Join-Path $root "capture-report-$stamp.txt"
New-Item -ItemType File -Path $labelFile -Force | Out-Null

Write-Host "Starting read-only capture (max $Seconds s)..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $Exe -ArgumentList @('--capture-modes', "$Seconds", "`"$capFile`"") -PassThru
Start-Sleep -Milliseconds 800
Write-Host ""
Write-Host "Capture is running. In MSI Center set a mode, wait ~3 s, then press ENTER here and type a label." -ForegroundColor Green
Write-Host "Type 'q' as the label to finish." -ForegroundColor Green
Write-Host ""

$printed = 0
function Show-NewLines {
    if (-not (Test-Path $capFile)) { return }
    $fs = [System.IO.File]::Open($capFile, 'Open', 'Read', 'ReadWrite,Delete')
    $sr = New-Object System.IO.StreamReader($fs)
    $all = $sr.ReadToEnd() -split "`r?`n"
    $sr.Dispose(); $fs.Dispose()
    $script:printed = [Math]::Min($script:printed, $all.Count)
    for ($i = $script:printed; $i -lt $all.Count; $i++) {
        $l = $all[$i]
        if ($l -match 'snapshot \(0x00|BASELINE \(0x00') { continue }   # keep the console readable; full data is in the report
        if ($l.Trim()) { Write-Host $l -ForegroundColor DarkGray }
    }
    $script:printed = $all.Count
}

try {
    while (-not $proc.HasExited) {
        Show-NewLines
        if ([Console]::KeyAvailable) {
            [void][Console]::ReadKey($true)
            $label = Read-Host "Label for what you just set in MSI Center (q = finish)"
            if ($label -eq 'q') { break }
            $line = "[{0}] >>> LABEL: {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $label
            Add-Content -Path $labelFile -Value $line
            Write-Host $line -ForegroundColor Yellow
        }
        Start-Sleep -Milliseconds 250
    }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 300 }
    Show-NewLines
    $lines = @()
    if (Test-Path $capFile) { $lines += Get-Content $capFile }
    $lines += Get-Content $labelFile
    $lines | Sort-Object { if ($_ -match '^\[(\d\d:\d\d:\d\d\.\d+)\]') { $Matches[1] } else { '' } } -Stable |
        Set-Content -Path $report -Encoding UTF8
    Write-Host ""
    Write-Host "Report written: $report" -ForegroundColor Cyan
}
