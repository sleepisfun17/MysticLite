using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using HidSharp;
using Microsoft.Win32.SafeHandles;
using MysticLite.Models;

namespace MysticLite.Hid;

public static class MysticLightHid
{
    public const int MsiVendorId = 0x1462;

    private static string SupportedIds => string.Join("/", MsiBoard.All.Select(b => $"0x{b.ProductId:X4}"));

    private static (MsiBoard Board, string DevicePath)? _cachedDevice;

    /// <summary>The supported MSI board in this PC and its HID device path, or null. Cached after first positive match.</summary>
    private static (MsiBoard Board, string DevicePath)? FindDevicePath(bool forceRefresh = false)
    {
        if (!forceRefresh && _cachedDevice is { } cached) return cached;
        foreach (HidDevice d in DeviceList.Local.GetHidDevices(MsiVendorId))
        {
            if (MsiBoard.Find(d.ProductID) is { } board)
            {
                _cachedDevice = (board, d.DevicePath);
                return _cachedDevice;
            }
        }
        _cachedDevice = null;
        return null;
    }

    public static MsiBoard? DetectBoard() => FindDevicePath()?.Board;

    private static readonly byte[] CandidateReportIds = [0x52, 0x53, 0x80, 0x81, 0x82];
    private const int Report50Length = 290;
    private const int Report52Length = 761;

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool HidD_GetFeature(
        SafeFileHandle hidDeviceObject,
        byte[] reportBuffer,
        int reportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetFeature(
        SafeFileHandle hidDeviceObject,
        byte[] reportBuffer,
        int reportBufferLength);

    /// <summary>Opens the Mystic Light HID interface for reading only (used by the capture tool).</summary>
    public static SafeFileHandle? OpenReadOnly(out string? error)
    {
        error = null;
        string? path = FindDevicePath()?.DevicePath;
        if (path is null)
        {
            error = $"Mystic Light HID device (VID 0x{MsiVendorId:X4}, PID {SupportedIds}) not found.";
            return null;
        }

        SafeFileHandle handle = CreateFile(path, GenericRead, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            error = $"CreateFile failed: {new Win32Exception(err).Message} (Win32={err})";
            handle.Dispose();
            return null;
        }
        return handle;
    }

    /// <summary>Reads Feature Report 0x52 (761 bytes). Returns null on failure.</summary>
    public static byte[]? ReadFeature52(SafeFileHandle handle)
    {
        byte[] buffer = new byte[Report52Length];
        buffer[0] = 0x52;
        return HidD_GetFeature(handle, buffer, buffer.Length) ? buffer : null;
    }

    public static bool ApplyConfig(AppConfig config, out string? error) =>
        ApplyConfig(config, ApplyTargets.All, out error, out _, out _, out _);

    /// <param name="boardApplied">True once the motherboard (HID) write succeeded, even if the RAM step then failed.</param>
    public static bool ApplyConfig(AppConfig config, out string? error, out bool boardApplied) =>
        ApplyConfig(config, ApplyTargets.All, out error, out boardApplied, out _, out _);

    public static bool ApplyConfig(AppConfig config, ApplyTargets targets, out string? error, out bool boardApplied, out bool ramApplied, out bool gpuApplied)
    {
        error = null;
        boardApplied = false;
        ramApplied = false;
        gpuApplied = false;

        if (!targets.Any) return true;

        if (FindDevicePath() is not { } found)
        {
            if (AsrockPolychromeUsbController.IsPresent())
            {
                if (targets.Board)
                {
                    var asrock = new AsrockPolychromeUsbController();
                    if (!asrock.Apply(config, out error)) return false;
                    boardApplied = true;
                }
                if (targets.Ram)
                {
                    if (!MysticLite.Smbus.RamLighting.Apply(config, out string? asrockRamError))
                    {
                        error = $"Motherboard applied; RAM failed: {asrockRamError}";
                        return false;
                    }
                    ramApplied = true;
                }
                if (targets.Gpu)
                {
                    if (!MysticLite.Gpu.GpuLighting.Apply(config, out string? asrockGpuError))
                    {
                        error = $"Board and RAM applied; GPU failed: {asrockGpuError}";
                        return false;
                    }
                    gpuApplied = true;
                }
                return true;
            }

            error = $"No supported RGB motherboard controller found (MSI 0x{MsiVendorId:X4}:{SupportedIds} or ASRock 0x{AsrockPolychromeUsbController.VendorId:X4}:0x{AsrockPolychromeUsbController.ProductId:X4}).";
            return false;
        }

        var (msiBoard, devicePath) = found;

        if (targets.Board)
        {
            SafeFileHandle handle = CreateFile(
                devicePath,
                GenericRead | GenericWrite,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                handle.Dispose();
                // Device path can change after sleep/USB re-enumeration; retry once with a fresh scan.
                if (FindDevicePath(forceRefresh: true) is { } refreshed)
                {
                    (msiBoard, devicePath) = refreshed;
                    handle = CreateFile(devicePath, GenericRead | GenericWrite, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                }
            }

            using (handle)
            {
                if (handle.IsInvalid)
                {
                    int openErr = Marshal.GetLastWin32Error();
                    _cachedDevice = null;
                    error = $"CreateFile failed: {new Win32Exception(openErr).Message} (Win32={openErr})";
                    return false;
                }

                byte[] buffer = new byte[Report52Length];
                buffer[0] = 0x52;

                if (!HidD_GetFeature(handle, buffer, buffer.Length))
                {
                    int getErr = Marshal.GetLastWin32Error();
                    error = $"HidD_GetFeature(0x52, {buffer.Length}B) failed: {new Win32Exception(getErr).Message} (Win32={getErr})";
                    return false;
                }

                ReportEncoder.ApplyZones(buffer, config, msiBoard);

                if (!HidD_SetFeature(handle, buffer, buffer.Length))
                {
                    int setErr = Marshal.GetLastWin32Error();
                    error = $"HidD_SetFeature(0x52, {buffer.Length}B) failed: {new Win32Exception(setErr).Message} (Win32={setErr})";
                    return false;
                }
            }

            boardApplied = true;
        }

        if (targets.Ram && msiBoard.HasRamLighting)
        {
            if (!MysticLite.Smbus.RamLighting.Apply(config, out string? ramError))
            {
                error = $"Motherboard applied; RAM failed: {ramError}";
                return false;
            }
            ramApplied = true;
        }
        else if (targets.Ram)
        {
            ramApplied = true;
        }

        if (targets.Gpu)
        {
            if (!MysticLite.Gpu.GpuLighting.Apply(config, out string? gpuError))
            {
                error = $"Board and RAM applied; GPU failed: {gpuError}";
                return false;
            }
            gpuApplied = true;
        }

        return true;
    }

    public static void DumpHidDiagnostics(TextWriter output)
    {
        output.WriteLine($"MysticLite HID Diagnostic Dump");
        output.WriteLine(new string('=', 72));
        output.WriteLine($"[MSI Mystic Light] VID: 0x{MsiVendorId:X4}, PID: {SupportedIds}");

        var devices = DeviceList.Local.GetHidDevices(MsiVendorId).Where(d => MsiBoard.Find(d.ProductID) is not null).ToList();

        if (devices.Count == 0)
        {
            output.WriteLine($"No matching HID devices found for VID 0x1462, PID {SupportedIds}.");
            var msiDevices = DeviceList.Local.GetHidDevices(MsiVendorId).ToList();
            if (msiDevices.Count > 0)
            {
                output.WriteLine($"Found {msiDevices.Count} other MSI (0x1462) HID device(s):");
                foreach (var d in msiDevices)
                {
                    output.WriteLine($"  - PID: 0x{d.ProductID:X4} | {SafeGet(() => d.GetProductName())} | {d.DevicePath}");
                }
            }
            output.WriteLine();
            DumpAsrockHid(output);
            return;
        }

        output.WriteLine($"Found {devices.Count} matching HID interface(s):");
        output.WriteLine();

        for (int i = 0; i < devices.Count; i++)
        {
            var dev = devices[i];
            output.WriteLine($"[{i}] {SafeGet(() => dev.GetProductName()) ?? "(Unknown Product)"}");
            output.WriteLine($"    Manufacturer        : {SafeGet(() => dev.GetManufacturer()) ?? "(Unknown)"}");
            output.WriteLine($"    SerialNumber        : {SafeGet(() => dev.GetSerialNumber()) ?? "(None)"}");
            output.WriteLine($"    ReleaseNumber       : {dev.ReleaseNumber}");
            output.WriteLine($"    DevicePath          : {dev.DevicePath}");
            output.WriteLine($"    MaxInputReportLen   : {dev.GetMaxInputReportLength()}");
            output.WriteLine($"    MaxOutputReportLen  : {dev.GetMaxOutputReportLength()}");
            output.WriteLine($"    MaxFeatureReportLen : {dev.GetMaxFeatureReportLength()}");

            try
            {
                var desc = dev.GetReportDescriptor();
                foreach (var r in desc.FeatureReports)
                {
                    output.WriteLine($"    Descriptor Feature  : ID=0x{r.ReportID:X2}, Length={r.Length} bytes");
                }
            }
            catch (Exception ex)
            {
                output.WriteLine($"    Descriptor Error    : {ex.Message}");
            }

            int featureLen = dev.GetMaxFeatureReportLength();
            if (featureLen <= 0)
            {
                output.WriteLine("    Feature Reports     : (None supported on this interface)");
                output.WriteLine();
                continue;
            }

            if (!dev.TryOpen(out HidStream? stream))
            {
                output.WriteLine("    Feature Reports     : Failed to open device stream (access denied or in use).");
                output.WriteLine();
                continue;
            }

            using (stream)
            {
                DumpReport50(output, stream, featureLen);

                foreach (byte reportId in CandidateReportIds)
                {
                    byte[] buffer = new byte[featureLen];
                    buffer[0] = reportId;
                    try
                    {
                        stream.GetFeature(buffer);
                        output.WriteLine($"    Feature Report 0x{reportId:X2} ({buffer.Length} bytes):");
                        if (reportId == 0x52 && buffer.Length >= 761)
                        {
                            output.WriteLine("      [0x00..0xBF] Zone Table:");
                            WriteHexDumpRange(output, buffer, 0x00, 0xC0, "      ");
                            output.WriteLine("      [752..760] Tail / Commit:");
                            WriteHexDumpRange(output, buffer, 752, 9, "      ");
                        }
                        else
                        {
                            WriteHexDumpRange(output, buffer, 0, 0x40, "      ");
                            var extra = new StringBuilder();
                            for (int k = 0x40; k < buffer.Length; k++)
                            {
                                if (buffer[k] != 0) extra.Append($"[{k}]=0x{buffer[k]:X2} ");
                            }
                            output.WriteLine($"      Non-zero beyond 0x3F: {(extra.Length == 0 ? "(none)" : extra.ToString())}");
                        }
                    }
                    catch (Exception ex)
                    {
                        output.WriteLine($"    Feature Report 0x{reportId:X2} : Not readable ({ex.GetType().Name}: {ex.Message})");
                    }
                }
            }

            output.WriteLine();
        }

        DumpAsrockHid(output);
    }

    private static void DumpAsrockHid(TextWriter output)
    {
        const int asrockVid = 0x26CE;
        output.WriteLine($"[ASRock Polychrome USB] VID: 0x{asrockVid:X4}");
        var asrockDevices = DeviceList.Local.GetHidDevices(asrockVid).ToList();
        if (asrockDevices.Count == 0)
        {
            output.WriteLine("No ASRock (0x26CE) HID devices found.");
            return;
        }

        output.WriteLine($"Found {asrockDevices.Count} ASRock HID interface(s):");
        for (int i = 0; i < asrockDevices.Count; i++)
        {
            var dev = asrockDevices[i];
            output.WriteLine($"[{i}] PID: 0x{dev.ProductID:X4} | {SafeGet(() => dev.GetProductName()) ?? "(Unknown)"}");
            output.WriteLine($"    Manufacturer        : {SafeGet(() => dev.GetManufacturer()) ?? "(Unknown)"}");
            output.WriteLine($"    SerialNumber        : {SafeGet(() => dev.GetSerialNumber()) ?? "(None)"}");
            output.WriteLine($"    DevicePath          : {dev.DevicePath}");
            output.WriteLine($"    MaxInputReportLen   : {dev.GetMaxInputReportLength()}");
            output.WriteLine($"    MaxOutputReportLen  : {dev.GetMaxOutputReportLength()}");
            output.WriteLine($"    MaxFeatureReportLen : {dev.GetMaxFeatureReportLength()}");
            try
            {
                var desc = dev.GetReportDescriptor();
                foreach (var r in desc.InputReports)
                    output.WriteLine($"    Descriptor Input    : ID=0x{r.ReportID:X2}, Length={r.Length} bytes");
                foreach (var r in desc.OutputReports)
                    output.WriteLine($"    Descriptor Output   : ID=0x{r.ReportID:X2}, Length={r.Length} bytes");
                foreach (var r in desc.FeatureReports)
                    output.WriteLine($"    Descriptor Feature  : ID=0x{r.ReportID:X2}, Length={r.Length} bytes");
            }
            catch (Exception ex)
            {
                output.WriteLine($"    Descriptor Error    : {ex.Message}");
            }
            output.WriteLine();
        }
    }

    private static void DumpReport50(TextWriter output, HidStream stream, int maxFeatureLen)
    {
        byte[]? buffer = TryGetFeature(stream, 0x50, Report50Length)
                      ?? (maxFeatureLen != Report50Length ? TryGetFeature(stream, 0x50, maxFeatureLen) : null);

        if (buffer is null)
        {
            output.WriteLine("    Feature Report 0x50 : Not readable.");
            return;
        }

        output.WriteLine($"    Feature Report 0x50 (buffer {buffer.Length} bytes, showing 290-byte layout):");
        for (int slot = 0; slot < 18; slot++)
        {
            int start = 1 + slot * 16;
            var hex = new StringBuilder(48);
            for (int j = 0; j < 16; j++)
            {
                hex.Append($"{buffer[start + j]:X2} ");
            }
            output.WriteLine($"      Slot {slot:D2} [0x{start:X3}..0x{start + 15:X3}]: {hex}");
        }

        if (buffer.Length > 289)
        {
            output.WriteLine($"      Commit/Store [289 / 0x121]: 0x{buffer[289]:X2}");
        }
        output.WriteLine();
    }

    private static byte[]? TryGetFeature(HidStream stream, byte reportId, int length)
    {
        if (length <= 0) return null;
        byte[] buffer = new byte[length];
        buffer[0] = reportId;
        try
        {
            stream.GetFeature(buffer);
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    private static string? SafeGet(Func<string> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return null;
        }
    }

    private static void WriteHexDump(TextWriter output, byte[] data, string indent) =>
        WriteHexDumpRange(output, data, 0, data.Length, indent);

    private static void WriteHexDumpRange(TextWriter output, byte[] data, int startOffset, int length, string indent)
    {
        int end = Math.Min(data.Length, startOffset + length);
        for (int offset = startOffset; offset < end; offset += 16)
        {
            int count = Math.Min(16, data.Length - offset);
            var hex = new StringBuilder(48);
            var ascii = new StringBuilder(16);

            for (int j = 0; j < 16; j++)
            {
                if (j < count)
                {
                    byte b = data[offset + j];
                    hex.Append($"{b:X2} ");
                    ascii.Append(b is >= 32 and <= 126 ? (char)b : '.');
                }
                else
                {
                    hex.Append("   ");
                }
            }

            output.WriteLine($"{indent}0x{offset:X2}: {hex} | {ascii}");
        }
    }
}
