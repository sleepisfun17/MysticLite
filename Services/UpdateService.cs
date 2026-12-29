using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using MysticLite.Models;

namespace MysticLite.Services;

/// <summary>
/// Checks GitHub Releases (sleepisfun17/MysticLite) and applies verified zip updates safely
/// into the install directory with automatic rollback on failure.
/// </summary>
public static class UpdateService
{
    public const string RepoOwner = "sleepisfun17";
    public const string RepoName = "MysticLite";
    private const string LatestReleaseUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public static Version CurrentVersion { get; } = ReadCurrentVersion();

    public static string CurrentVersionText => AppVersion.Format(CurrentVersion);

    private static readonly Lazy<HttpClient> LazyHttp = new(CreateHttpClient);
    private static HttpClient Http => LazyHttp.Value;

    private static Version ReadCurrentVersion()
    {
        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is not null ? AppVersion.Normalize(v) : new Version(0, 0, 0);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MysticLite/{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public sealed record CheckResult(UpdateRelease? Release, string? Error);

    public static async Task<CheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(LatestReleaseUrl, ct);
            if (!resp.IsSuccessStatusCode)
                return new CheckResult(null, $"GitHub returned HTTP {(int)resp.StatusCode}.");

            string json = await resp.Content.ReadAsStringAsync(ct);
            UpdateRelease? release = UpdateManifestParser.ParseGitHubRelease(json, CurrentVersion);
            return new CheckResult(release, null);
        }
        catch (Exception ex)
        {
            AppLog.Warn("update", ex);
            return new CheckResult(null, ex.Message);
        }
    }

    /// <summary>
    /// Downloads the release zip + SHA256SUMS.txt, verifies the SHA-256 hash, validates required files,
    /// and launches a detached swapper script that replaces the install directory and restarts MysticLite.
    /// Caller should exit the app immediately when this returns (true, null).
    /// </summary>
    public static async Task<(bool Launched, string? Error)> DownloadAndLaunchInstallerAsync(
        UpdateRelease release,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.ChecksumsUrl))
            return (false, "Release is missing SHA256SUMS.txt; refusing unverified update.");

        string workDir = Path.Combine(Path.GetTempPath(), $"MysticLite-update-{release.Tag}-{Guid.NewGuid():N}");
        string zipPath = Path.Combine(workDir, release.ZipFileName);
        string stageDir = Path.Combine(workDir, "stage");
        string backupDir = Path.Combine(workDir, "backup");
        string scriptPath = Path.Combine(workDir, "apply-update.ps1");

        try
        {
            Directory.CreateDirectory(workDir);

            progress?.Report($"Downloading {release.Tag}...");
            string checksumsText = await Http.GetStringAsync(release.ChecksumsUrl, ct);
            string? expectedHash = UpdateManifestParser.ParseSha256(checksumsText, release.ZipFileName);
            if (expectedHash is null)
                return (false, $"SHA256SUMS.txt does not list {release.ZipFileName}.");

            using (Stream netStream = await Http.GetStreamAsync(release.ZipUrl, ct))
            using (var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await netStream.CopyToAsync(fileStream, ct);
            }

            progress?.Report("Verifying download integrity...");
            string actualHash;
            using (var readStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] digest = await SHA256.HashDataAsync(readStream, ct);
                actualHash = Convert.ToHexString(digest).ToLowerInvariant();
            }

            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                AppLog.Warn("update", $"SHA-256 mismatch for {release.ZipFileName}: expected {expectedHash}, got {actualHash}");
                TryDeleteDir(workDir);
                return (false, "Download checksum mismatch; update aborted.");
            }

            progress?.Report("Extracting update...");
            ZipFile.ExtractToDirectory(zipPath, stageDir, overwriteFiles: true);

            string[] required = ["MysticLite.exe", "MysticLite.dll", "MysticLite.runtimeconfig.json", Path.Combine("Modules", "SmbusI801.bin"), Path.Combine("Modules", "SmbusPIIX4.bin")];
            foreach (string rel in required)
            {
                string full = Path.Combine(stageDir, rel);
                if (!File.Exists(full) || new FileInfo(full).Length == 0)
                {
                    TryDeleteDir(workDir);
                    return (false, $"Update package is missing required file: {rel}");
                }
            }

            string installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            bool registerTask = TaskSchedulerService.IsRegistered();
            string relaunchArgs = Program.StartInTray ? "--tray" : "";

            File.WriteAllText(scriptPath, BuildSwapperScript(
                pid: Environment.ProcessId,
                installDir: installDir,
                stageDir: stageDir,
                backupDir: backupDir,
                workDir: workDir,
                registerTask: registerTask,
                relaunchArgs: relaunchArgs));

            progress?.Report("Installing update and restarting...");
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = !IsElevated(),
                Verb = IsElevated() ? "" : "runas",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process.Start(psi);
            AppLog.Info("update", $"launched update swapper for {release.Tag} into {installDir}");
            return (true, null);
        }
        catch (Exception ex)
        {
            AppLog.Warn("update", ex);
            TryDeleteDir(workDir);
            return (false, ex.Message);
        }
    }

    private static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* best effort */ }
    }

    private static string PsEscape(string s) => s.Replace("'", "''");

    private static string BuildSwapperScript(
        int pid,
        string installDir,
        string stageDir,
        string backupDir,
        string workDir,
        bool registerTask,
        string relaunchArgs)
    {
        string inst = PsEscape(installDir);
        string stage = PsEscape(stageDir);
        string backup = PsEscape(backupDir);
        string work = PsEscape(workDir);
        string args = PsEscape(relaunchArgs);
        string regFlag = registerTask ? "$true" : "$false";

        return $$"""
            $ErrorActionPreference = 'Stop'
            $targetPid = {{pid}}
            $installDir = '{{inst}}'
            $stageDir = '{{stage}}'
            $backupDir = '{{backup}}'
            $workDir = '{{work}}'
            $registerTask = {{regFlag}}
            $relaunchArgs = '{{args}}'

            for ($i = 0; $i -lt 60; $i++) {
                if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 250
            }
            if (Get-Process -Id $targetPid -ErrorAction SilentlyContinue) {
                Stop-Process -Id $targetPid -Force -ErrorAction SilentlyContinue
                Start-Sleep -Milliseconds 500
            }

            New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
            Copy-Item -Path (Join-Path $installDir '*') -Destination $backupDir -Recurse -Force -ErrorAction SilentlyContinue

            try {
                # Copy staged release into installDir without touching any config.json if present.
                $items = Get-ChildItem -LiteralPath $stageDir -Force
                foreach ($item in $items) {
                    if ($item.Name -ieq 'config.json') { continue }
                    Copy-Item -LiteralPath $item.FullName -Destination $installDir -Recurse -Force
                }
            } catch {
                # Roll back on failure.
                Copy-Item -Path (Join-Path $backupDir '*') -Destination $installDir -Recurse -Force -ErrorAction SilentlyContinue
            }

            $exe = Join-Path $installDir 'MysticLite.exe'
            if ($registerTask -and (Test-Path -LiteralPath $exe)) {
                Start-Process -FilePath $exe -ArgumentList '--register-task' -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue
            }
            if (Test-Path -LiteralPath $exe) {
                if ($relaunchArgs) {
                    Start-Process -FilePath $exe -ArgumentList $relaunchArgs
                } else {
                    Start-Process -FilePath $exe
                }
            }

            Start-Sleep -Seconds 2
            Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
            """;
    }
}
