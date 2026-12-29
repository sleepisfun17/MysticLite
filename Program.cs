using System.IO;
using System.Runtime.InteropServices;
using MysticLite.Hid;
using MysticLite.Services;

namespace MysticLite;

public static class Program
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    /// <summary>Started with --tray: no window, apply once, stay resident for sleep/unlock re-apply.</summary>
    public static bool StartInTray { get; private set; }

    private static Mutex? _singleInstance;
    public static EventWaitHandle? ShowRequested { get; private set; }
    private const string ShowEventName = @"Local\MysticLite.Show";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--dump-hid", StringComparison.OrdinalIgnoreCase)))
        {
            EnsureConsole();
            MysticLightHid.DumpHidDiagnostics(Console.Out);
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--dump-gpu", StringComparison.OrdinalIgnoreCase)))
        {
            EnsureConsole();
            int gi = Array.FindIndex(args, a => a.Equals("--dump-gpu", StringComparison.OrdinalIgnoreCase));
            TextWriter w = gi + 1 < args.Length ? new StreamWriter(args[gi + 1]) { AutoFlush = true } : Console.Out;
            try { Gpu.AdlI2c.DumpDiagnostics(w); }
            catch (Exception ex) { w.WriteLine("GPU probe error: " + ex.Message); }
            w.Flush();
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--dump-asrock", StringComparison.OrdinalIgnoreCase)))
        {
            EnsureConsole();
            int ai = Array.FindIndex(args, a => a.Equals("--dump-asrock", StringComparison.OrdinalIgnoreCase));
            TextWriter w = ai + 1 < args.Length ? new StreamWriter(args[ai + 1]) { AutoFlush = true } : Console.Out;
            AsrockPolychromeUsbController.DumpDiagnostics(w);
            w.WriteLine();
            w.WriteLine("HyperX / Kingston Fury SMBus 0x27 register dump (0x00..0x3F):");
            try
            {
                using var smbus = MysticLite.Smbus.PawnIoSmbus.OpenAny(
                    Path.Combine(AppContext.BaseDirectory, "Modules"), out string moduleUsed);
                w.WriteLine($"Module: {moduleUsed}");
                for (int row = 0; row < 0x40; row += 16)
                {
                    var line = new System.Text.StringBuilder($"  0x{row:X2}: ");
                    for (int col = 0; col < 16; col++)
                    {
                        byte? v = smbus.ReadByteData(0x27, (byte)(row + col));
                        line.Append(v is null ? "-- " : $"{v:X2} ");
                    }
                    w.WriteLine(line.ToString());
                }
                w.WriteLine();
                w.WriteLine("HyperX / Kingston Fury SMBus 0x27 register dump (0xD0..0xEF):");
                for (int row = 0xD0; row < 0xF0; row += 16)
                {
                    var line = new System.Text.StringBuilder($"  0x{row:X2}: ");
                    for (int col = 0; col < 16; col++)
                    {
                        byte? v = smbus.ReadByteData(0x27, (byte)(row + col));
                        line.Append(v is null ? "-- " : $"{v:X2} ");
                    }
                    w.WriteLine(line.ToString());
                }
            }
            catch (Exception ex)
            {
                w.WriteLine($"SMBus error: {ex.Message}");
            }
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--dump-smbus", StringComparison.OrdinalIgnoreCase)))
        {
            EnsureConsole();
            int di = Array.FindIndex(args, a => a.Equals("--dump-smbus", StringComparison.OrdinalIgnoreCase));
            TextWriter w = di + 1 < args.Length ? new StreamWriter(args[di + 1]) { AutoFlush = true } : Console.Out;
            try
            {
                using var smbus = MysticLite.Smbus.PawnIoSmbus.OpenAny(
                    Path.Combine(AppContext.BaseDirectory, "Modules"), out string moduleUsed);
                w.WriteLine($"SMBus module: {moduleUsed}");
                w.WriteLine("SMBus read-only probe (read byte data, register 0x00):");
                for (byte addr = 0x50; addr <= 0x5F; addr++)
                {
                    byte? v = smbus.ReadByteData(addr, 0x00);
                    w.WriteLine($"  0x{addr:X2}: {(v is null ? "no response" : $"0x{v:X2}")}");
                }
                w.WriteLine("Receive-byte scan 0x08..0x77 (skipping 0x30-0x37, 0x50-0x57):");
                for (byte addr = 0x08; addr <= 0x77; addr++)
                {
                    if (addr is >= 0x30 and <= 0x37 or >= 0x50 and <= 0x57) continue;
                    byte? v = smbus.ReceiveByte(addr);
                    if (v is not null) w.WriteLine($"  0x{addr:X2}: responds (0x{v:X2})");
                }
                w.WriteLine("scan done");
                w.WriteLine("ASRock Polychrome SMBus candidate (0x6A):");
                byte? asrockResp = smbus.ReceiveByte(0x6A);
                w.WriteLine($"  0x6A: {(asrockResp is null ? "no response" : $"responds (0x{asrockResp:X2})")}");
                w.WriteLine("HyperX / Kingston Fury candidates (0x27, 0x60..0x63):");
                foreach (byte hx in new byte[] { 0x27, 0x60, 0x61, 0x62, 0x63 })
                {
                    byte? hxResp = smbus.ReceiveByte(hx);
                    w.WriteLine($"  0x{hx:X2}: {(hxResp is null ? "no response" : $"responds (0x{hxResp:X2})")}");
                }
                w.WriteLine("ENE (Trident Z RGB) candidates:");
                foreach (byte a in new byte[] { 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x4F, 0x66, 0x67, 0x39, 0x3A, 0x3B, 0x3C, 0x3D })
                {
                    if (smbus.ReceiveByte(a) is null) continue;
                    if (!smbus.LooksLikeEne(a)) { w.WriteLine($"  0x{a:X2}: responds but not ENE"); continue; }
                    var name = new System.Text.StringBuilder();
                    for (ushort i = 0; i < 16; i++)
                    {
                        byte c = smbus.EneRead(a, (ushort)(0x1000 + i)) ?? 0;
                        name.Append(c >= 32 && c < 127 ? (char)c : '.');
                    }
                    byte? mode = smbus.EneRead(a, 0x8021);
                    byte? cnt = smbus.EneRead(a, 0x1C02);
                    w.WriteLine($"  0x{a:X2}: ENE device \"{name}\" mode=0x{mode:X2} ledcount(cfg)=0x{cnt:X2}");
                }
            }
            catch (Exception ex)
            {
                w.WriteLine($"SMBus error: {ex.Message}");
                return 1;
            }
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--capture-modes", StringComparison.OrdinalIgnoreCase)))
        {
            // --capture-modes [seconds] [outfile]: read-only watcher for Feature Report 0x52 (see scripts\capture-modes.ps1).
            int ci = Array.FindIndex(args, a => a.Equals("--capture-modes", StringComparison.OrdinalIgnoreCase));
            int seconds = 600;
            string? outFile = null;
            for (int k = ci + 1; k < args.Length && !args[k].StartsWith("--"); k++)
            {
                if (int.TryParse(args[k], out int s)) seconds = Math.Clamp(s, 5, 3600);
                else outFile = args[k];
            }
            outFile ??= Path.Combine(AppPaths.DataDir, $"capture-modes-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            using var stream = new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            using var writer = new StreamWriter(stream) { AutoFlush = true };
            return MysticLite.Hid.ModeCapture.Run(writer, TimeSpan.FromSeconds(seconds));
        }

        if (args.Any(a => string.Equals(a, "--register-task", StringComparison.OrdinalIgnoreCase)))
        {
            // Used by deploy.bat after copying to Program Files: points the logon task at this exe. No hardware access.
            EnsureConsole();
            var cfg = ConfigService.Load();
            if (TaskSchedulerService.Register(cfg.ReapplyOnWake, out string? regError))
            {
                Console.WriteLine("Logon task registered for " + Environment.ProcessPath);
                return 0;
            }
            Console.Error.WriteLine("Logon task registration failed: " + regError);
            return 1;
        }

        if (args.Any(a => string.Equals(a, "--apply-and-exit", StringComparison.OrdinalIgnoreCase)))
        {
            var config = ConfigService.Load();
            int pi = Array.FindIndex(args, a => a.Equals("--profile", StringComparison.OrdinalIgnoreCase));
            if (pi >= 0)
            {
                string profileName = pi + 1 < args.Length ? args[pi + 1] : "";
                if (!config.LoadProfile(profileName))
                {
                    AppLog.Warn("cli", new InvalidOperationException("Profile not found: " + profileName));
                    EnsureConsole();
                    Console.Error.WriteLine($"Profile '{profileName}' not found.");
                    return 2;
                }
            }
            if (MysticLightHid.ApplyConfig(config, out string? error))
            {
                AppLog.Info("apply", "apply-and-exit: ok");
                return 0;
            }
            AppLog.Warn("apply", "apply-and-exit: failed: " + error);
            EnsureConsole();
            Console.Error.WriteLine(error ?? "ApplyConfig failed.");
            return 1;
        }

        // RAM lighting (PawnIO SMBus) needs admin: relaunch the UI elevated once.
        using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
        {
            if (!new System.Security.Principal.WindowsPrincipal(identity)
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = Environment.ProcessPath!,
                        Arguments = string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "\\\"") + "\"")),
                        UseShellExecute = true,
                        Verb = "runas"
                    });
                    return 0;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // UAC declined: continue unelevated (motherboard works, RAM will report the error).
                }
            }
        }

        StartInTray = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

        // One resident copy: a second launch just asks the first to show its window.
        _singleInstance = new Mutex(true, @"Local\MysticLite.Single", out bool firstInstance);
        if (!firstInstance)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { /* first copy is starting or not reachable */ }
            return 0;
        }
        ShowRequested = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        var app = new App();
        app.InitializeComponent();

        // No StartupUri: in --tray mode MainWindow is never constructed until the user opens it.
        // AppHost owns the tray icon, WakeWatcher, hardware apply lock, and debouncers.
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        using var host = new AppHost(app.Dispatcher);
        if (!StartInTray) host.ShowWindow();
        return app.Run();
    }

    private static void EnsureConsole()
    {
        if (!AttachConsole(AttachParentProcess))
        {
            AllocConsole();
        }
    }
}
