param([switch]$Elevated, [string]$LogPath, [switch]$SkipTests, [switch]$CreateShortcut)
$ErrorActionPreference = 'Stop'
# Repository root is the parent of this script folder, so the script works from any working directory.
$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $LogPath) {
    $logDirectory = Join-Path $repoRoot 'obj\publish-logs'
    $null = New-Item -ItemType Directory -Path $logDirectory -Force
    $LogPath = Join-Path $logDirectory ("publish-{0}-{1}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'), [Guid]::NewGuid().ToString('N'))
    [IO.File]::WriteAllText($LogPath, '', [Text.UTF8Encoding]::new($false))
}
function Write-PublishMessage([string]$Message) {
    $line = '[{0}] {1}' -f (Get-Date -Format 'HH:mm:ss'), $Message
    Write-Host $line
    [IO.File]::AppendAllText($LogPath, $line + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
}

# The app runs elevated (PawnIO), and only an elevated process can stop an elevated copy.
# Keep the original console visible while the elevated worker writes its log.
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    $reader = $null
    try {
        Write-Host "Publish log: $LogPath"
        Write-Host 'Requesting Administrator access. Accept the Windows prompt to continue...'
        $elevateArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevated -LogPath `"$LogPath`""
        if ($SkipTests) { $elevateArgs += ' -SkipTests' }
        if ($CreateShortcut) { $elevateArgs += ' -CreateShortcut' }
        $helper = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList $elevateArgs
        $stream = [IO.File]::Open($LogPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8)
        while (-not $helper.HasExited) {
            while ($null -ne ($line = $reader.ReadLine())) { Write-Host $line }
            Start-Sleep -Milliseconds 200
            $helper.Refresh()
        }
        while ($null -ne ($line = $reader.ReadLine())) { Write-Host $line }
        $helper.WaitForExit()
        $code = $helper.ExitCode
    } catch {
        Write-Host "Could not start or monitor the publisher: $($_.Exception.Message)" -ForegroundColor Red
        $code = 1
    } finally {
        if ($reader) { $reader.Dispose() }
    }
    exit $code
}

$stage = 'initialization'
try {
    $repo = $repoRoot
    $destination = Join-Path $repo 'Publish'
    $executable = Join-Path $destination 'MysticLite.exe'
    $project = Join-Path $repo 'MysticLite.csproj'
    Write-PublishMessage "Publish log: $LogPath"
    Write-PublishMessage "Destination: $destination"

    $stage = 'checking prerequisites'
    Write-PublishMessage '[1/5] Checking the .NET SDK and project...'
    $null = Get-Command dotnet -ErrorAction Stop
    if (-not (Test-Path -LiteralPath $project)) { throw 'Application project not found.' }

    $stage = 'running unit tests'
    if ($SkipTests) {
        Write-PublishMessage '[2/5] Unit tests skipped (-SkipTests).'
    } else {
        Write-PublishMessage '[2/5] Running unit tests (they link pure logic only; no hardware is touched)...'
        $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try {
            & dotnet test (Join-Path $repo 'MysticLite.Tests\MysticLite.Tests.csproj') --nologo --verbosity minimal 2>&1 | ForEach-Object { Write-PublishMessage $_.ToString() }
            $testCode = $LASTEXITCODE
        } finally { $ErrorActionPreference = $previous }
        if ($testCode -ne 0) { throw "Unit tests failed with exit code $testCode." }
    }

    $stage = 'stopping the destination application'
    Write-PublishMessage 'Checking for a running copy in the Publish folder (dev copies elsewhere are left alone)...'
    $matching = 0
    foreach ($instance in @(Get-Process -Name MysticLite -ErrorAction SilentlyContinue)) {
        if ($instance.Path -ne $executable) { continue }
        $matching++
        Write-PublishMessage "Requesting close of MysticLite PID $($instance.Id)..."
        # The app hides to the tray on close, so a normal close usually does not exit it; it keeps no unsaved state.
        $null = $instance.CloseMainWindow()
        if (-not $instance.WaitForExit(3000)) {
            $instance.Refresh()
            if (-not $instance.HasExited -and $instance.Path -eq $executable) {
                Write-PublishMessage "Stopping PID $($instance.Id) (tray app does not exit on close)."
                $instance.Kill()
                if (-not $instance.WaitForExit(10000)) { throw 'MysticLite did not stop after forced termination.' }
            }
        }
    }
    if ($matching -eq 0) { Write-PublishMessage 'No running destination copy found.' }

    $stage = 'Release build and publish'
    Write-PublishMessage '[3/5] Restoring packages, compiling Release and publishing files...'
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        & dotnet publish $project -c Release -r win-x64 --no-self-contained -p:PublishReadyToRun=true -o $destination --verbosity minimal --nologo 2>&1 | ForEach-Object { Write-PublishMessage $_.ToString() }
        $publishCode = $LASTEXITCODE
    } finally { $ErrorActionPreference = $previous }
    if ($publishCode -ne 0) { throw "Publish failed with exit code $publishCode." }

    $stage = 'validating published assets'
    Write-PublishMessage '[4/5] Validating required files and runtime configuration...'
    $legacyConfig = Join-Path $destination 'config.json'
    if (Test-Path -LiteralPath $legacyConfig) {
        Remove-Item -LiteralPath $legacyConfig -Force
        Write-PublishMessage 'Removed stale Publish\config.json so builds stay machine-independent.'
    }
    $required = @('MysticLite.exe','MysticLite.dll','MysticLite.deps.json','MysticLite.runtimeconfig.json','HidSharp.dll','Modules\SmbusI801.bin','Modules\SmbusPIIX4.bin','LICENSE','THIRD-PARTY-NOTICES.txt')
    foreach ($relative in $required) {
        $file = Get-Item -LiteralPath (Join-Path $destination $relative)
        if ($file.Length -eq 0) { throw "Empty published file: $relative" }
    }
    $null = Get-Content -LiteralPath (Join-Path $destination 'MysticLite.runtimeconfig.json') -Raw | ConvertFrom-Json
    if (-not (Test-Path -LiteralPath 'C:\Program Files\PawnIO\PawnIOLib.dll')) {
        Write-PublishMessage 'WARNING: PawnIO is not installed on this PC; RAM lighting will report an error until it is.'
    }
    Write-PublishMessage "Validated $($required.Count) required files and runtime configuration."

    $stage = 'updating the Desktop shortcut'
    if (-not $CreateShortcut) {
        Write-PublishMessage "[5/5] Desktop shortcut skipped (use -CreateShortcut to create 'MysticLite.lnk')."
    } else {
        Write-PublishMessage '[5/5] Updating the Desktop shortcut (MysticLite.lnk)...'
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'MysticLite.lnk'))
        $shortcut.TargetPath = $executable
        $shortcut.WorkingDirectory = $destination
        $shortcut.Save()
    }
    Write-PublishMessage "SUCCESS: Published $executable"
    Write-PublishMessage 'Application remains closed. You can launch MysticLite manually.'
    exit 0
} catch {
    Write-PublishMessage "FAILED during ${stage}: $($_.Exception.Message)"
    Write-PublishMessage "Review the full output in $LogPath"
    exit 1
}
