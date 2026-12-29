param([switch]$Elevated)
# Copies Publish\ to C:\Program Files\MysticLite (admin-only write) and points the logon task at it.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repo 'Publish'
$target = Join-Path $env:ProgramFiles 'MysticLite'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host 'Requesting Administrator access...'
    $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevated"
    exit $p.ExitCode
}

try {
    if (-not (Test-Path (Join-Path $source 'MysticLite.exe'))) { throw "Publish\MysticLite.exe not found. Run build.bat first." }

    Write-Host 'Stopping running MysticLite...'
    Get-Process MysticLite -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500

    Write-Host "Copying to $target ..."
    $null = New-Item -ItemType Directory -Path $target -Force
    # Mutable data lives in %AppData%\MysticLite, so mirroring is safe. A legacy config.json in Publish\ is migrated on first run.
    & robocopy $source $target /MIR /NJH /NJS /NDL /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed with code $LASTEXITCODE" }

    Write-Host 'Registering the logon task for the installed copy...'
    $exe = Join-Path $target 'MysticLite.exe'
    $proc = Start-Process $exe -ArgumentList '--register-task' -Wait -PassThru -NoNewWindow
    if ($proc.ExitCode -ne 0) { throw "Logon task registration failed (exit $($proc.ExitCode)). Use the button in Profiles & settings." }

    Write-Host 'Creating Start Menu shortcut...'
    $shortcutPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\MysticLite.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($shortcutPath)
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $target
    $lnk.IconLocation = "$exe,0"
    $lnk.Description = 'MSI Mystic Light controller'
    $lnk.Save()

    Write-Host ''
    Write-Host "SUCCESS: installed to $target"
    Write-Host 'Launch from Start Menu / PowerToys Command Palette, or run.bat. Config and log are in %AppData%\MysticLite.'
    exit 0
}
catch {
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
