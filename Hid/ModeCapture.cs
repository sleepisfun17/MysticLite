using System.IO;
using HidSharp;
using Microsoft.Win32.SafeHandles;

namespace MysticLite.Hid;

/// <summary>
/// Passive watcher: polls Feature Report 0x52 (read-only, never writes) and logs every change decoded.
/// Run it while changing modes in MSI Center to learn which bytes/values each MSI mode produces.
/// </summary>
public static class ModeCapture
{
    private const int PollMs = 400;

    public static int Run(TextWriter log, TimeSpan duration)
    {
        void Line(string text) => log.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {text}");

        SafeFileHandle? handle = MysticLightHid.OpenReadOnly(out string? error);
        if (handle is null)
        {
            Line("ERROR: " + error);
            return 1;
        }

        using (handle)
        {
            Line($"Capture started for {duration.TotalSeconds:0}s. Read-only: Feature Report 0x52 every {PollMs} ms.");
            byte[]? baseline = ReadStable(handle);
            if (baseline is null) { Line("ERROR: could not read report 0x52."); return 1; }

            Line("BASELINE (0x00..0xBF): " + ReportAnalyzer.Hex(baseline, 0, 0xC0));
            foreach (var rec in ReportAnalyzer.Records)
                Line($"  {rec.Name,-16} @0x{rec.Offset:X2}: {ReportAnalyzer.Describe(baseline, rec)}");
            Line($"  commit byte [760] = 0x{baseline[ReportEncoder.CommitByteIndex]:X2}");

            var unknownSeen = new HashSet<byte>();
            ReportNewModes(baseline, unknownSeen, Line);

            byte[] last = baseline;
            int change = 0;
            DateTime end = DateTime.UtcNow + duration;

            while (DateTime.UtcNow < end)
            {
                Thread.Sleep(PollMs);
                byte[]? now = MysticLightHid.ReadFeature52(handle);
                if (now is null) continue;
                if (ReportAnalyzer.Diff(last, now).Count == 0) continue;

                // Debounce: MSI Center may write in several steps. Wait until the report holds still.
                byte[] settled = now;
                for (int i = 0; i < 6; i++)
                {
                    Thread.Sleep(PollMs);
                    byte[]? again = MysticLightHid.ReadFeature52(handle);
                    if (again is null) break;
                    if (ReportAnalyzer.Diff(settled, again).Count == 0) break;
                    settled = again;
                }

                change++;
                Line($"--- CHANGE #{change} ---");
                foreach (string l in ReportAnalyzer.FormatChanges(last, settled)) Line("  " + l);
                Line("  snapshot (0x00..0xBF): " + ReportAnalyzer.Hex(settled, 0, 0xC0));
                ReportNewModes(settled, unknownSeen, Line);
                last = settled;
            }

            Line($"Capture finished. {change} change(s) seen." +
                 (unknownSeen.Count > 0 ? " New mode values: " + string.Join(", ", unknownSeen.OrderBy(m => m).Select(m => $"0x{m:X2}")) : " No unknown mode values seen."));
        }
        return 0;
    }

    private static void ReportNewModes(byte[] report, HashSet<byte> seen, Action<string> line)
    {
        foreach (var (record, mode) in ReportAnalyzer.ModesInUse(report))
        {
            if (ReportAnalyzer.IsKnownMode(mode) || !seen.Add(mode)) continue;
            line($"  *** NEW MODE VALUE 0x{mode:X2} first seen in {record} ***");
        }
    }

    /// <summary>Two identical consecutive reads, so we never baseline against a half-written report.</summary>
    private static byte[]? ReadStable(SafeFileHandle handle)
    {
        byte[]? prev = MysticLightHid.ReadFeature52(handle);
        for (int i = 0; i < 5 && prev is not null; i++)
        {
            Thread.Sleep(150);
            byte[]? next = MysticLightHid.ReadFeature52(handle);
            if (next is not null && ReportAnalyzer.Diff(prev, next).Count == 0) return next;
            prev = next;
        }
        return prev;
    }
}
